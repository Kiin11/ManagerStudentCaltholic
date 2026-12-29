using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.RegularExpressions;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// Tải lại các tệp log (.log.gz) đã đẩy lên Google Drive, giải nén streaming vào PrivateUploads/restored_logs
    /// và tự động xóa sau đúng 10 phút để bảo vệ dung lượng đĩa của máy chủ/container.
    /// </summary>
    public class RestoredDriveLogService : IRestoredDriveLogService
    {
        private const long MaxDecompressedBytes = 200L * 1024 * 1024; // 200 MB anti-gzip-bomb cap
        private const int StreamBufferSize = 65536;
        private static readonly TimeSpan AutoDeleteTtl = TimeSpan.FromMinutes(10);
        private static readonly Regex SafeNameRegex = new(@"[^a-zA-Z0-9._-]", RegexOptions.Compiled);
        private static readonly Regex RestoredPrefixRegex = new(@"^drive_(\d+)_", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private const int FileLockStripeCount = 16;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<RestoredDriveLogService> _logger;
        private readonly ConcurrentDictionary<string, RestoredDriveLogItemDto> _activeLogs = new(StringComparer.OrdinalIgnoreCase);
        private readonly SemaphoreSlim[] _fileLockStripes = CreateFileLockStripes();
        private volatile bool _initialDiskScanDone;

        private static SemaphoreSlim[] CreateFileLockStripes()
        {
            var locks = new SemaphoreSlim[FileLockStripeCount];
            for (int i = 0; i < FileLockStripeCount; i++) locks[i] = new SemaphoreSlim(1, 1);
            return locks;
        }

        private SemaphoreSlim GetFileLock(long cloudMediaFileId) =>
            _fileLockStripes[(int)((ulong)cloudMediaFileId % FileLockStripeCount)];

        public TimeSpan RetentionDuration => AutoDeleteTtl;

        public RestoredDriveLogService(
            IServiceScopeFactory scopeFactory,
            IWebHostEnvironment env,
            ILogger<RestoredDriveLogService> logger)
        {
            _scopeFactory = scopeFactory;
            _env = env;
            _logger = logger;

            // Khôi phục trạng thái và dọn tệp quá hạn ngay khi ứng dụng khởi động
            CleanupExpiredLogs();
        }

        public async Task<(bool Success, string Message, RestoredDriveLogItemDto? Item)> RestoreFromDriveAsync(
            long cloudMediaFileId,
            string? restoredBy,
            CancellationToken ct = default)
        {
            if (cloudMediaFileId <= 0)
            {
                return (false, "Mã tệp log trên Google Drive không hợp lệ.", null);
            }

            CleanupExpiredLogs();

            var fileLock = GetFileLock(cloudMediaFileId);
            await fileLock.WaitAsync(ct);

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<ParishDbContext>();
                var storageService = scope.ServiceProvider.GetRequiredService<IGoogleDriveStorageService>();

                var media = await dbContext.CloudMediaFiles
                    .AsNoTracking()
                    .FirstOrDefaultAsync(f => f.Id == cloudMediaFileId && f.Category == CloudMediaCategory.SystemLog, ct);

                if (media == null)
                {
                    return (false, $"Không tìm thấy bản ghi log hệ thống (ID={cloudMediaFileId}).", null);
                }

                if (!string.Equals(media.SyncStatus, CloudSyncStatus.Success, StringComparison.OrdinalIgnoreCase))
                {
                    return (false, $"Tệp '{media.OriginalFileName}' chưa ở trạng thái đồng bộ thành công (Status={media.SyncStatus}).", null);
                }

                var restoredRoot = EnsureRestoredLogsDirectory();
                string restoredFileName = BuildRestoredFileName(media.Id, media.OriginalFileName);
                string finalPath = EnsureContainedPath(restoredRoot, restoredFileName);

                // Nếu tệp đã được giải nén sẵn và vẫn tồn tại hợp lệ -> gia hạn thêm 10 phút ngay, không cần tải lại từ Drive
                if (File.Exists(finalPath))
                {
                    var existingInfo = new FileInfo(finalPath);
                    var nowUtc = DateTime.UtcNow;
                    var expiresUtc = nowUtc.Add(AutoDeleteTtl);
                    try
                    {
                        File.SetLastWriteTimeUtc(finalPath, nowUtc);
                    }
                    catch
                    {
                        // Ignore timestamp update failure
                    }

                    var refreshedItem = new RestoredDriveLogItemDto
                    {
                        CloudMediaFileId = media.Id,
                        OriginalArchiveName = media.OriginalFileName,
                        RestoredFileName = restoredFileName,
                        FileSizeBytes = existingInfo.Length,
                        RestoredAtUtc = nowUtc,
                        ExpiresAtUtc = expiresUtc,
                        RestoredBy = restoredBy
                    };

                    _activeLogs[restoredFileName] = refreshedItem;

                    return (
                        true,
                        $"Tệp '{restoredFileName}' đã có sẵn trong bộ nhớ tạm. Đã gia hạn thời gian tự động xóa thêm 10 phút.",
                        refreshedItem);
                }

                var downloadResult = await storageService.DownloadAsync(media.Id, ct);
                if (downloadResult == null || downloadResult.ContentStream == null)
                {
                    return (false, $"Không thể tải tệp '{media.OriginalFileName}' từ Google Drive. Vui lòng kiểm tra kết nối Drive.", null);
                }

                var tmpPath = EnsureContainedPath(restoredRoot, $".tmp_{Guid.NewGuid():N}.part");
                bool movedToFinal = false;

                try
                {
                    await using (downloadResult.ContentStream)
                    {
                        bool isGzip = media.OriginalFileName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
                            || (media.ContentType?.Contains("gzip", StringComparison.OrdinalIgnoreCase) ?? false);

                        long writtenBytes = await ExtractOrCopyToFileAsync(
                            downloadResult.ContentStream,
                            tmpPath,
                            isGzip,
                            ct);

                        File.Move(tmpPath, finalPath, overwrite: true);
                        movedToFinal = true;

                        var nowUtc = DateTime.UtcNow;
                        var expiresUtc = nowUtc.Add(AutoDeleteTtl);
                        try
                        {
                            File.SetLastWriteTimeUtc(finalPath, nowUtc);
                        }
                        catch
                        {
                            // Ignore timestamp update failure
                        }

                        var item = new RestoredDriveLogItemDto
                        {
                            CloudMediaFileId = media.Id,
                            OriginalArchiveName = media.OriginalFileName,
                            RestoredFileName = restoredFileName,
                            FileSizeBytes = writtenBytes,
                            RestoredAtUtc = nowUtc,
                            ExpiresAtUtc = expiresUtc,
                            RestoredBy = restoredBy
                        };

                        _activeLogs[restoredFileName] = item;

                        _logger.LogInformation(
                            "AUDIT DRIVE_LOG_RESTORE: User={User}, CloudMediaId={MediaId}, RestoredFile={File}, SizeBytes={Size}, AutoDeleteAtUtc={ExpiresAtUtc}",
                            restoredBy ?? "Admin",
                            media.Id,
                            restoredFileName,
                            writtenBytes,
                            expiresUtc);

                        return (
                            true,
                            $"Đã tải và giải nén thành công '{media.OriginalFileName}' ({Math.Round(writtenBytes / 1024.0, 1)} KB). Tệp tạm sẽ tự động xóa sau 10 phút.",
                            item);
                    }
                }
                catch (InvalidDataException ex)
                {
                    _logger.LogWarning(ex, "Tệp nén GZip không hợp lệ khi giải nén CloudMediaId={MediaId}.", media.Id);
                    return (false, $"Tệp '{media.OriginalFileName}' bị lỗi định dạng nén GZip, không thể giải nén.", null);
                }
                catch (InvalidOperationException ex)
                {
                    return (false, ex.Message, null);
                }
                finally
                {
                    if (!movedToFinal)
                    {
                        SafeDeleteFile(tmpPath);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi ngoại lệ khi tải và giải nén log từ Google Drive (CloudMediaId={MediaId}).", cloudMediaFileId);
                return (false, $"Lỗi hệ thống khi lấy lại log từ Drive: {ex.Message}", null);
            }
            finally
            {
                fileLock.Release();
            }
        }

        public List<RestoredDriveLogItemDto> GetActiveRestoredLogs()
        {
            CleanupExpiredLogs();

            return _activeLogs.Values
                .Where(x => x.ExpiresAtUtc > DateTime.UtcNow)
                .OrderByDescending(x => x.RestoredAtUtc)
                .ToList();
        }

        public bool TryGetRestoredLogPath(
            string? fileName,
            out string fullPath,
            out RestoredDriveLogItemDto? item)
        {
            fullPath = string.Empty;
            item = null;

            CleanupExpiredLogs();

            if (string.IsNullOrWhiteSpace(fileName))
            {
                return false;
            }

            var safeFileName = Path.GetFileName(fileName.Trim());
            if (string.IsNullOrWhiteSpace(safeFileName)
                || !string.Equals(safeFileName, fileName.Trim(), StringComparison.Ordinal)
                || !safeFileName.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var rootDir = GetRestoredLogsDirectory();
            if (!Directory.Exists(rootDir))
            {
                return false;
            }

            string candidate;
            try
            {
                candidate = EnsureContainedPath(rootDir, safeFileName);
            }
            catch
            {
                return false;
            }

            if (!File.Exists(candidate))
            {
                _activeLogs.TryRemove(safeFileName, out _);
                return false;
            }

            if (!_activeLogs.TryGetValue(safeFileName, out var tracked))
            {
                var info = new FileInfo(candidate);
                var restoredAtUtc = DateTime.SpecifyKind(info.LastWriteTimeUtc, DateTimeKind.Utc);
                var expiresAtUtc = restoredAtUtc.Add(AutoDeleteTtl);
                if (expiresAtUtc <= DateTime.UtcNow)
                {
                    SafeDeleteFile(candidate);
                    return false;
                }

                tracked = BuildFallbackMetadata(info, restoredAtUtc, expiresAtUtc);
                _activeLogs[safeFileName] = tracked;
            }

            if (tracked.ExpiresAtUtc <= DateTime.UtcNow)
            {
                _activeLogs.TryRemove(safeFileName, out _);
                SafeDeleteFile(candidate);
                return false;
            }

            fullPath = candidate;
            item = tracked;
            return true;
        }

        public bool DeleteRestoredLog(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return false;
            }

            var safeFileName = Path.GetFileName(fileName.Trim());
            if (string.IsNullOrWhiteSpace(safeFileName)
                || !string.Equals(safeFileName, fileName.Trim(), StringComparison.Ordinal)
                || !safeFileName.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            bool removed = _activeLogs.TryRemove(safeFileName, out _);
            var rootDir = GetRestoredLogsDirectory();

            try
            {
                if (Directory.Exists(rootDir))
                {
                    var candidate = EnsureContainedPath(rootDir, safeFileName);
                    if (File.Exists(candidate))
                    {
                        File.Delete(candidate);
                        removed = true;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể xóa thủ công tệp log giải nén tạm {FileName}.", safeFileName);
            }

            return removed;
        }

        public int CleanupExpiredLogs()
        {
            // Performance Optimization: Short-circuit in O(1) when startup disk sweep already ran and no restored logs are active
            if (_initialDiskScanDone && _activeLogs.IsEmpty)
            {
                return 0;
            }

            int deletedCount = 0;
            var nowUtc = DateTime.UtcNow;
            var rootDir = GetRestoredLogsDirectory();

            // 1. Kiểm tra danh sách đang theo dõi trên RAM
            foreach (var kvp in _activeLogs)
            {
                if (kvp.Value.ExpiresAtUtc <= nowUtc)
                {
                    if (_activeLogs.TryRemove(kvp.Key, out _))
                    {
                        try
                        {
                            var fullPath = EnsureContainedPath(rootDir, kvp.Key);
                            if (File.Exists(fullPath))
                            {
                                File.Delete(fullPath);
                                deletedCount++;
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Không thể tự động xóa tệp log tạm hết hạn {FileName}.", kvp.Key);
                        }
                    }
                }
            }

            // 2. Quét trực tiếp thư mục PrivateUploads/restored_logs để xử lý cả tệp tồn dư sau khi restart ứng dụng
            if (Directory.Exists(rootDir))
            {
                FileInfo[] files;
                try
                {
                    files = new DirectoryInfo(rootDir).GetFiles("*", SearchOption.TopDirectoryOnly);
                }
                catch
                {
                    files = Array.Empty<FileInfo>();
                }

                foreach (var info in files)
                {
                    var lastWriteUtc = DateTime.SpecifyKind(info.LastWriteTimeUtc, DateTimeKind.Utc);
                    var diskExpiresUtc = lastWriteUtc.Add(AutoDeleteTtl);

                    // Tệp tạm .part cũ hơn 10 phút cũng dọn luôn
                    if (info.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                    {
                        if (diskExpiresUtc <= nowUtc)
                        {
                            SafeDeleteFile(info.FullName);
                            deletedCount++;
                        }
                        continue;
                    }

                    if (!info.Name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (_activeLogs.TryGetValue(info.Name, out var tracked))
                    {
                        if (tracked.ExpiresAtUtc <= nowUtc)
                        {
                            _activeLogs.TryRemove(info.Name, out _);
                            SafeDeleteFile(info.FullName);
                            deletedCount++;
                        }
                    }
                    else if (diskExpiresUtc <= nowUtc)
                    {
                        SafeDeleteFile(info.FullName);
                        deletedCount++;
                    }
                    else
                    {
                        // Nạp lại metadata cho tệp chưa hết hạn sau restart
                        _activeLogs.TryAdd(info.Name, BuildFallbackMetadata(info, lastWriteUtc, diskExpiresUtc));
                    }
                }
            }

            _initialDiskScanDone = true;

            if (deletedCount > 0)
            {
                _logger.LogInformation(
                    "[RestoredDriveLogCleanup] Đã tự động xóa {Count} tệp log giải nén tạm từ Google Drive quá hạn 10 phút.",
                    deletedCount);
            }

            return deletedCount;
        }

        public (int Count, double TotalSizeMb) GetStorageSummary()
        {
            var active = GetActiveRestoredLogs();
            double totalMb = Math.Round(active.Sum(x => x.FileSizeBytes) / (1024.0 * 1024.0), 2);
            return (active.Count, totalMb);
        }

        private static async Task<long> ExtractOrCopyToFileAsync(
            Stream inputStream,
            string destinationPath,
            bool isGzip,
            CancellationToken ct)
        {
            await using var outputStream = new FileStream(
                destinationPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: StreamBufferSize,
                options: FileOptions.Asynchronous);

            Stream readStream = isGzip
                ? new GZipStream(inputStream, CompressionMode.Decompress, leaveOpen: true)
                : inputStream;

            var buffer = ArrayPool<byte>.Shared.Rent(StreamBufferSize);
            long totalWritten = 0;

            try
            {
                while (true)
                {
                    int bytesRead = await readStream.ReadAsync(buffer.AsMemory(0, StreamBufferSize), ct);
                    if (bytesRead <= 0)
                    {
                        break;
                    }

                    totalWritten += bytesRead;
                    if (totalWritten > MaxDecompressedBytes)
                    {
                        throw new InvalidOperationException(
                            $"Tệp log sau khi giải nén vượt quá ngưỡng an toàn {MaxDecompressedBytes / (1024 * 1024)} MB.");
                    }

                    await outputStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                }

                await outputStream.FlushAsync(ct);
                return totalWritten;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
                if (isGzip)
                {
                    await readStream.DisposeAsync();
                }
            }
        }

        private static string BuildRestoredFileName(long cloudMediaFileId, string originalArchiveName)
        {
            var baseName = Path.GetFileName(originalArchiveName?.Trim() ?? string.Empty);
            if (baseName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            {
                baseName = baseName[..^3];
            }

            if (string.IsNullOrWhiteSpace(baseName))
            {
                baseName = $"log_{cloudMediaFileId}.log";
            }

            baseName = SafeNameRegex.Replace(baseName, "_");
            if (!baseName.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
            {
                baseName += ".log";
            }

            return $"drive_{cloudMediaFileId}_{baseName}";
        }

        private static RestoredDriveLogItemDto BuildFallbackMetadata(
            FileInfo info,
            DateTime restoredAtUtc,
            DateTime expiresAtUtc)
        {
            long mediaId = 0;
            var match = RestoredPrefixRegex.Match(info.Name);
            if (match.Success)
            {
                long.TryParse(match.Groups[1].Value, out mediaId);
            }

            return new RestoredDriveLogItemDto
            {
                CloudMediaFileId = mediaId,
                OriginalArchiveName = $"{info.Name}.gz",
                RestoredFileName = info.Name,
                FileSizeBytes = info.Length,
                RestoredAtUtc = restoredAtUtc,
                ExpiresAtUtc = expiresAtUtc,
                RestoredBy = "System"
            };
        }

        private string GetRestoredLogsDirectory()
            => Path.GetFullPath(Path.Combine(_env.ContentRootPath, "PrivateUploads", "restored_logs"));

        private string EnsureRestoredLogsDirectory()
        {
            var dir = GetRestoredLogsDirectory();
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static string EnsureContainedPath(string rootDir, string fileName)
        {
            var fullRoot = Path.GetFullPath(rootDir);
            if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
            {
                fullRoot += Path.DirectorySeparatorChar;
            }

            var combined = Path.GetFullPath(Path.Combine(fullRoot, fileName));
            if (!combined.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("Đường dẫn tệp log giải nén không hợp lệ.");
            }

            return combined;
        }

        private static void SafeDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Ignore cleanup failure
            }
        }
    }

    /// <summary>
    /// Background worker chạy định kỳ mỗi 30 giây để đảm bảo các tệp log giải nén từ Google Drive
    /// được xóa tự động ngay khi hết hạn 10 phút.
    /// </summary>
    public class RestoredLogCleanupBackgroundService : BackgroundService
    {
        private readonly IRestoredDriveLogService _restoredLogService;
        private readonly ILogger<RestoredLogCleanupBackgroundService> _logger;
        private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(2);

        public RestoredLogCleanupBackgroundService(
            IRestoredDriveLogService restoredLogService,
            ILogger<RestoredLogCleanupBackgroundService> logger)
        {
            _restoredLogService = restoredLogService;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                using var timer = new PeriodicTimer(CheckInterval);
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    try
                    {
                        _restoredLogService.CleanupExpiredLogs();
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Lỗi khi dọn dẹp tự động tệp log giải nén tạm từ Google Drive.");
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Graceful shutdown
            }
        }
    }
}
