using System.Globalization;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// Quản lý bộ đệm file local cho ảnh Banner Popup (BANNER_BG):
    /// - Tuyệt đối không lưu binary ảnh trên Redis (chỉ lưu metadata chiến dịch trong Redis).
    /// - Phục vụ đọc Local-first (PrivateUploads/popup_banner_cache -> LocalFallbackPath -> Google Drive).
    /// - Job 00:00 hàng ngày (UTC+7) đồng bộ ảnh chiến dịch đang hiệu lực về local và dọn an toàn ảnh hết hạn/chưa tới ngày.
    /// </summary>
    public class PopupBannerCacheService : IPopupBannerCacheService
    {
        private const string CacheFolderRelative = "PrivateUploads/popup_banner_cache";
        private static readonly SemaphoreSlim SyncGate = new(1, 1);

        private readonly ParishDbContext _context;
        private readonly IGoogleDriveStorageService _storageService;
        private readonly IWebHostEnvironment _env;
        private readonly GoogleDriveOptions _driveOptions;
        private readonly ILogger<PopupBannerCacheService> _logger;

        public PopupBannerCacheService(
            ParishDbContext context,
            IGoogleDriveStorageService storageService,
            IWebHostEnvironment env,
            IOptions<GoogleDriveOptions> driveOptions,
            ILogger<PopupBannerCacheService> logger)
        {
            _context = context;
            _storageService = storageService;
            _env = env;
            _driveOptions = driveOptions.Value;
            _logger = logger;
        }

        public CloudDownloadResult? TryOpenLocalBanner(CloudMediaFile media)
        {
            if (media == null || media.Id <= 0)
            {
                return null;
            }

            // 1. Ưu tiên file trong thư mục cache chiến dịch đang hiệu lực (PrivateUploads/popup_banner_cache)
            var cachedPath = FindExistingLocalCacheFile(media);
            if (!string.IsNullOrWhiteSpace(cachedPath))
            {
                var opened = OpenReadStreamSafe(cachedPath, media, "LOCAL_CACHE");
                if (opened != null)
                {
                    return opened;
                }
            }

            // 2. Nếu không có trong cache chiến dịch nhưng đang có bản LocalFallbackPath trên server thì đọc luôn từ local
            if (!string.IsNullOrWhiteSpace(media.LocalFallbackPath)
                && TryResolveContainedFallbackPath(media.LocalFallbackPath, out var fallbackPath)
                && File.Exists(fallbackPath))
            {
                var opened = OpenReadStreamSafe(fallbackPath, media, CloudStorageProvider.LocalFallback);
                if (opened != null)
                {
                    return opened;
                }
            }

            return null;
        }

        public async Task<PopupBannerSyncReportDto> SyncDailyBannerCacheAsync()
        {
            var report = new PopupBannerSyncReportDto
            {
                VietnamDate = VietnamTimeHelper.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            };

            if (!await SyncGate.WaitAsync(0))
            {
                _logger.LogInformation("[PopupBannerSync] Một tác vụ đồng bộ ảnh banner khác đang chạy, bỏ qua lượt chồng chéo.");
                return report;
            }

            try
            {
                var todayVn = VietnamTimeHelper.Today;
                var cacheRoot = GetCacheRoot();

                // 1. Xác định toàn bộ ảnh thuộc các chiến dịch đang hiệu lực trong ngày hôm nay (UTC+7)
                var activeCampaigns = await _context.InAppPopups
                    .AsNoTracking()
                    .Include(p => p.BackgroundSchedules)
                    .Where(p => p.IsActive)
                    .ToListAsync();

                var effectiveCampaigns = activeCampaigns
                    .Where(p => (!p.StartDate.HasValue || todayVn >= p.StartDate.Value.Date)
                             && (!p.EndDate.HasValue || todayVn <= p.EndDate.Value.Date))
                    .ToList();

                report.ActiveCampaignCount = effectiveCampaigns.Count;

                var activeMediaIds = new HashSet<long>();
                foreach (var campaign in effectiveCampaigns)
                {
                    if (campaign.DefaultBgCloudFileId.HasValue && campaign.DefaultBgCloudFileId.Value > 0)
                    {
                        activeMediaIds.Add(campaign.DefaultBgCloudFileId.Value);
                    }

                    foreach (var schedule in campaign.BackgroundSchedules)
                    {
                        if (schedule.CloudFileId > 0)
                        {
                            activeMediaIds.Add(schedule.CloudFileId);
                        }
                    }
                }

                report.ActiveMediaCount = activeMediaIds.Count;

                // 2. Lấy toàn bộ metadata BANNER_BG (kể cả đã xóa mềm để không vô tình xóa file local duy nhất)
                var allBannerMedia = await _context.CloudMediaFiles
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(f => f.Category == CloudMediaCategory.BannerBg)
                    .ToListAsync();

                foreach (var media in allBannerMedia)
                {
                    try
                    {
                        bool isActiveToday = !media.IsDeleted && activeMediaIds.Contains(media.Id);
                        if (isActiveToday)
                        {
                            await EnsureActiveBannerCachedLocallyAsync(media, cacheRoot, report);
                        }
                        else
                        {
                            await CleanupInactiveBannerSafelyAsync(media, report);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "[PopupBannerSync] Lỗi xử lý ảnh banner CloudMediaId={Id}.", media.Id);
                    }
                }

                // 3. Dọn các file .tmp tồn đọng quá 1 giờ trong thư mục cache
                CleanupStaleTempFiles(cacheRoot);

                // 4. Cảnh báo nếu có file rác trên đĩa không khớp bản ghi DB nào (không tự ý xóa khi chưa xác minh)
                var knownIds = allBannerMedia.Select(m => m.Id).ToHashSet();
                LogOrphanCacheFiles(cacheRoot, knownIds);

                _logger.LogInformation(
                    "[PopupBannerSync] Hoàn tất ngày {Date}: Chiến dịch hiệu lực={ActiveCampaigns}, Ảnh hiệu lực={ActiveMedia}, " +
                    "Đã có local={AlreadyCached}, Tải mới={Downloaded}, Đã xóa local={Deleted}, " +
                    "Đẩy Drive trước khi xóa={UploadedBeforeDelete}, Giữ lại (upload lỗi)={KeptUnsafe}, " +
                    "Bỏ qua (Drive lỗi mạng)={SkippedDrive}, Tải về lỗi={DownloadFailed}.",
                    report.VietnamDate,
                    report.ActiveCampaignCount,
                    report.ActiveMediaCount,
                    report.AlreadyCachedCount,
                    report.DownloadedToLocalCount,
                    report.DeletedLocalCount,
                    report.UploadedBeforeDeleteCount,
                    report.KeptUnsafeToDeleteCount,
                    report.SkippedDriveUnavailableCount,
                    report.DownloadFailedCount);
            }
            finally
            {
                SyncGate.Release();
            }

            return report;
        }

        private async Task EnsureActiveBannerCachedLocallyAsync(
            CloudMediaFile media,
            string cacheRoot,
            PopupBannerSyncReportDto report)
        {
            var existingCachePath = FindExistingLocalCacheFile(media);
            if (!string.IsNullOrWhiteSpace(existingCachePath))
            {
                report.AlreadyCachedCount++;
                return;
            }

            var targetPath = ResolveTargetLocalCachePath(media, cacheRoot);

            // Nếu đã có file fallback cục bộ trên server -> copy sang cache chiến dịch ngay (giữ nguyên fallback đến khi sync Drive xong)
            if (!string.IsNullOrWhiteSpace(media.LocalFallbackPath)
                && TryResolveContainedFallbackPath(media.LocalFallbackPath, out var fallbackPath)
                && File.Exists(fallbackPath))
            {
                var tmpCopyPath = Path.Combine(cacheRoot, $".tmp_{media.Id}_{Guid.NewGuid():N}");
                try
                {
                    File.Copy(fallbackPath, tmpCopyPath, overwrite: true);
                    File.Move(tmpCopyPath, targetPath, overwrite: true);
                    report.DownloadedToLocalCount++;
                    return;
                }
                finally
                {
                    SafeDeleteFile(tmpCopyPath);
                }
            }

            // Tải từ Google Drive về local cache (ghi ra file tạm trước rồi move nguyên tử)
            if (string.IsNullOrWhiteSpace(media.ExternalFileId))
            {
                _logger.LogWarning("[PopupBannerSync] Ảnh banner đang hiệu lực CloudMediaId={Id} không có cả bản local lẫn ExternalFileId.", media.Id);
                report.DownloadFailedCount++;
                return;
            }

            var downloadResult = await _storageService.DownloadAsync(media.Id);
            if (downloadResult == null)
            {
                _logger.LogWarning("[PopupBannerSync] Không thể tải ảnh banner đang hiệu lực CloudMediaId={Id} từ Google Drive.", media.Id);
                report.DownloadFailedCount++;
                return;
            }

            var tmpDownloadPath = Path.Combine(cacheRoot, $".tmp_{media.Id}_{Guid.NewGuid():N}");
            try
            {
                await using (downloadResult.ContentStream)
                await using (var fs = new FileStream(
                    tmpDownloadPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 65536,
                    options: FileOptions.Asynchronous))
                {
                    await downloadResult.ContentStream.CopyToAsync(fs, 65536);
                    await fs.FlushAsync();
                }

                var info = new FileInfo(tmpDownloadPath);
                if (info.Length <= 0)
                {
                    report.DownloadFailedCount++;
                    return;
                }

                File.Move(tmpDownloadPath, targetPath, overwrite: true);
                report.DownloadedToLocalCount++;
            }
            finally
            {
                SafeDeleteFile(tmpDownloadPath);
            }
        }

        private async Task CleanupInactiveBannerSafelyAsync(
            CloudMediaFile media,
            PopupBannerSyncReportDto report)
        {
            var localCachePaths = FindAllLocalCacheFiles(media.Id);
            string? fallbackPath = null;
            bool hasFallbackFile = !string.IsNullOrWhiteSpace(media.LocalFallbackPath)
                && TryResolveContainedFallbackPath(media.LocalFallbackPath, out fallbackPath)
                && File.Exists(fallbackPath);

            if (localCachePaths.Count == 0 && !hasFallbackFile)
            {
                return;
            }

            // Ảnh đã bị Admin xóa mềm chủ động -> chỉ dọn file local sót lại (nếu có), không đẩy lại lên Google Drive
            if (media.IsDeleted)
            {
                bool deletedLeftover = false;
                foreach (var path in localCachePaths)
                {
                    if (SafeDeleteFile(path))
                    {
                        deletedLeftover = true;
                    }
                }

                if (hasFallbackFile && fallbackPath != null && SafeDeleteFile(fallbackPath))
                {
                    deletedLeftover = true;
                }

                if (deletedLeftover)
                {
                    report.DeletedLocalCount++;
                }

                return;
            }

            // Kiểm tra thực tế trên Google Drive đã có bản lưu hay chưa
            var driveStatus = await _storageService.CheckFileExistsOnDriveAsync(media.ExternalFileId);

            if (driveStatus == DriveFileCheckStatus.UnavailableOrError)
            {
                // Lỗi mạng/cấu hình Drive -> không xóa local và cũng không upload lại để tránh trùng lặp
                _logger.LogWarning(
                    "[PopupBannerSync] Tạm giữ bản local cho CloudMediaId={Id} vì không thể xác minh Google Drive.",
                    media.Id);
                report.SkippedDriveUnavailableCount++;
                return;
            }

            if (driveStatus == DriveFileCheckStatus.NotFoundOrTrashed)
            {
                var sourceToUpload = hasFallbackFile && fallbackPath != null
                    ? fallbackPath
                    : localCachePaths[0];

                bool uploadedOk = await _storageService.EnsureLocalFileSyncedToDriveAsync(media.Id, sourceToUpload);
                if (!uploadedOk)
                {
                    // Upload lên Drive chưa thành công -> TUYỆT ĐỐI KHÔNG xóa bản local
                    _logger.LogWarning(
                        "[PopupBannerSync] Giữ lại bản local cho CloudMediaId={Id} vì đẩy lên Google Drive thất bại.",
                        media.Id);
                    report.KeptUnsafeToDeleteCount++;
                    return;
                }

                report.UploadedBeforeDeleteCount++;
            }
            else if (hasFallbackFile)
            {
                // Drive đã có sẵn file -> dọn metadata LocalFallbackPath còn sót lại
                var tracked = await _context.CloudMediaFiles
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(f => f.Id == media.Id);

                if (tracked != null)
                {
                    tracked.StorageProvider = CloudStorageProvider.GoogleDrive;
                    tracked.SyncStatus = CloudSyncStatus.Success;
                    tracked.LocalFallbackPath = null;
                    tracked.LastError = null;
                    tracked.UpdatedAt = DateTime.UtcNow;
                    tracked.SyncedAt ??= DateTime.UtcNow;
                    await _context.SaveChangesAsync();
                }
            }

            // Chỉ chạy tới đây khi đã xác nhận chắc chắn Google Drive đang giữ file an toàn
            bool deletedAny = false;
            foreach (var path in localCachePaths)
            {
                if (SafeDeleteFile(path))
                {
                    deletedAny = true;
                }
            }

            if (hasFallbackFile && fallbackPath != null && SafeDeleteFile(fallbackPath))
            {
                deletedAny = true;
            }

            if (deletedAny)
            {
                report.DeletedLocalCount++;
            }
        }

        public bool DeleteLocalBannerFiles(CloudMediaFile media)
        {
            if (media == null || media.Id <= 0)
            {
                return false;
            }

            bool deletedAny = false;
            foreach (var cachePath in FindAllLocalCacheFiles(media.Id))
            {
                if (SafeDeleteFile(cachePath))
                {
                    deletedAny = true;
                }
            }

            if (!string.IsNullOrWhiteSpace(media.LocalFallbackPath)
                && TryResolveContainedFallbackPath(media.LocalFallbackPath, out var fallbackPath)
                && SafeDeleteFile(fallbackPath))
            {
                deletedAny = true;
            }

            return deletedAny;
        }

        public async Task<int> PurgeDeletedBannersFromDriveAsync()
        {
            if (!await SyncGate.WaitAsync(0))
            {
                _logger.LogInformation("[PopupBannerPurge] Tác vụ đồng bộ/dọn banner đang chạy, bỏ qua lượt xóa Drive lúc này.");
                return 0;
            }

            int purgedCount = 0;
            try
            {
                var pendingDeletes = await _context.CloudMediaFiles
                    .IgnoreQueryFilters()
                    .Where(f => f.Category == CloudMediaCategory.BannerBg
                        && f.IsDeleted
                        && f.ExternalFileId != null
                        && f.ExternalFileId != string.Empty)
                    .OrderBy(f => f.DeletedAt ?? f.UpdatedAt ?? f.CreatedAt)
                    .ToListAsync();

                if (pendingDeletes.Count == 0)
                {
                    return 0;
                }

                foreach (var media in pendingDeletes)
                {
                    var externalId = media.ExternalFileId!;
                    bool deletedOnDrive = await _storageService.DeleteFileOnDriveOnlyAsync(externalId);
                    if (deletedOnDrive)
                    {
                        DeleteLocalBannerFiles(media);
                        media.ExternalFileId = null;
                        media.LocalFallbackPath = null;
                        media.LastError = null;
                        media.UpdatedAt = DateTime.UtcNow;
                        purgedCount++;
                    }
                    else
                    {
                        media.RetryCount++;
                        media.LastError = "Chưa xóa được tệp banner trên Google Drive, sẽ thử lại lúc 02:00 sáng hôm sau.";
                        media.UpdatedAt = DateTime.UtcNow;
                    }
                }

                await _context.SaveChangesAsync();

                _logger.LogInformation(
                    "[PopupBannerPurge] Hoàn tất dọn ảnh banner đã xóa trên Google Drive: Đã xóa={Purged}/{Total}.",
                    purgedCount,
                    pendingDeletes.Count);
            }
            finally
            {
                SyncGate.Release();
            }

            return purgedCount;
        }

        private string GetCacheRoot()
        {
            var root = Path.GetFullPath(Path.Combine(_env.ContentRootPath, CacheFolderRelative));
            Directory.CreateDirectory(root);
            return root;
        }

        private string GetLocalFallbackRoot()
        {
            var configured = string.IsNullOrWhiteSpace(_driveOptions.LocalFallbackRoot)
                ? "PrivateUploads/cloud_fallback"
                : _driveOptions.LocalFallbackRoot.Trim();

            var root = Path.IsPathRooted(configured)
                ? Path.GetFullPath(configured)
                : Path.GetFullPath(Path.Combine(_env.ContentRootPath, configured));

            Directory.CreateDirectory(root);
            return root;
        }

        private bool TryResolveContainedFallbackPath(string storedFallbackPath, out string fullPath)
        {
            fullPath = string.Empty;
            if (string.IsNullOrWhiteSpace(storedFallbackPath))
            {
                return false;
            }

            var fallbackRoot = GetLocalFallbackRoot();
            var normalizedRoot = EnsureTrailingSeparator(fallbackRoot);
            var sanitizedRelative = storedFallbackPath.Trim()
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar)
                .TrimStart(Path.DirectorySeparatorChar);

            if (Path.IsPathRooted(sanitizedRelative))
            {
                return false;
            }

            var candidate = Path.GetFullPath(Path.Combine(fallbackRoot, sanitizedRelative));
            if (!candidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            fullPath = candidate;
            return true;
        }

        private string ResolveTargetLocalCachePath(CloudMediaFile media, string cacheRoot)
        {
            var ext = ResolveSafeExtension(media);
            return EnsureContainedPath(cacheRoot, $"{media.Id}{ext}");
        }

        private string? FindExistingLocalCacheFile(CloudMediaFile media)
        {
            var cacheRoot = GetCacheRoot();
            var preferred = ResolveTargetLocalCachePath(media, cacheRoot);
            if (File.Exists(preferred) && new FileInfo(preferred).Length > 0)
            {
                return preferred;
            }

            foreach (var match in Directory.EnumerateFiles(cacheRoot, $"{media.Id}.*"))
            {
                if (!Path.GetFileName(match).StartsWith(".tmp_", StringComparison.OrdinalIgnoreCase)
                    && new FileInfo(match).Length > 0)
                {
                    return match;
                }
            }

            return null;
        }

        private List<string> FindAllLocalCacheFiles(long mediaId)
        {
            var cacheRoot = GetCacheRoot();
            return Directory.EnumerateFiles(cacheRoot, $"{mediaId}.*")
                .Where(p => !Path.GetFileName(p).StartsWith(".tmp_", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        private static string ResolveSafeExtension(CloudMediaFile media)
        {
            var ext = Path.GetExtension(media.StoredFileName);
            if (string.IsNullOrWhiteSpace(ext))
            {
                ext = Path.GetExtension(media.OriginalFileName);
            }

            ext = (ext ?? string.Empty).Trim().ToLowerInvariant();
            if (ext is ".webp" or ".jpg" or ".jpeg" or ".png" or ".gif")
            {
                return ext;
            }

            return (media.ContentType ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "image/jpeg" => ".jpg",
                "image/png" => ".png",
                "image/gif" => ".gif",
                _ => ".webp"
            };
        }

        private CloudDownloadResult? OpenReadStreamSafe(string filePath, CloudMediaFile media, string providerLabel)
        {
            try
            {
                var info = new FileInfo(filePath);
                if (!info.Exists || info.Length <= 0)
                {
                    return null;
                }

                var stream = new FileStream(
                    filePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    bufferSize: 65536,
                    options: FileOptions.Asynchronous);

                return new CloudDownloadResult
                {
                    ContentStream = stream,
                    ContentType = media.ContentType,
                    FileName = media.OriginalFileName,
                    FileSize = info.Length,
                    StorageProvider = providerLabel
                };
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[PopupBannerCache] Không thể mở file local {Path} cho CloudMediaId={Id}.", filePath, media.Id);
                return null;
            }
        }

        private void CleanupStaleTempFiles(string cacheRoot)
        {
            var cutoffUtc = DateTime.UtcNow.AddHours(-1);
            foreach (var file in Directory.EnumerateFiles(cacheRoot, ".tmp_*"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoffUtc)
                    {
                        File.Delete(file);
                    }
                }
                catch
                {
                    // Bỏ qua nếu file đang được sử dụng
                }
            }
        }

        private void LogOrphanCacheFiles(string cacheRoot, HashSet<long> knownIds)
        {
            foreach (var file in Directory.EnumerateFiles(cacheRoot))
            {
                var fileName = Path.GetFileName(file);
                if (fileName.StartsWith(".tmp_", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var nameNoExt = Path.GetFileNameWithoutExtension(fileName);
                if (!long.TryParse(nameNoExt, out var parsedId) || !knownIds.Contains(parsedId))
                {
                    _logger.LogWarning("[PopupBannerSync] Phát hiện file cache banner không khớp bản ghi DB: {FileName} (giữ nguyên để an toàn).", fileName);
                }
            }
        }

        private static string EnsureContainedPath(string rootDirectory, string childFileName)
        {
            var rootFull = Path.GetFullPath(rootDirectory);
            var normalizedRoot = EnsureTrailingSeparator(rootFull);
            var candidate = Path.GetFullPath(Path.Combine(rootFull, childFileName));
            if (!candidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("Đường dẫn tệp vượt ra ngoài thư mục cache cho phép.");
            }

            return candidate;
        }

        private static string EnsureTrailingSeparator(string path) =>
            path.EndsWith(Path.DirectorySeparatorChar)
                ? path
                : path + Path.DirectorySeparatorChar;

        private static bool SafeDeleteFile(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                    return true;
                }
            }
            catch
            {
                // Bỏ qua lỗi xóa file
            }

            return false;
        }
    }
}
