using ManagerStudentCaltholic.Models.DTOs;

namespace ManagerStudentCaltholic.Models.ViewModels
{
    public class LogEntryItem
    {
        public int Index { get; set; }
        public DateTime? Timestamp { get; set; }
        public string TimestampDisplay => Timestamp.HasValue ? Timestamp.Value.ToString("dd/MM/yyyy HH:mm:ss.fff") : "--";
        public string Level { get; set; } = "INF"; // INF, WRN, ERR, FTL, DBG
        public string Module { get; set; } = "HỆ THỐNG";
        public string Message { get; set; } = string.Empty;
        public string? Exception { get; set; }
        public string RawLine { get; set; } = string.Empty;

        // Các thuộc tính bóc tách tự động từ Structured Log
        public string? PerformedBy { get; set; }
        public string? IpAddress { get; set; }
        public string? HttpMethod { get; set; }
        public string? RequestPath { get; set; }
        public int? StatusCode { get; set; }
        public long? ElapsedMs { get; set; }
        public bool HasException => !string.IsNullOrWhiteSpace(Exception);
    }

    public class SystemHealthSummaryDto
    {
        // 1. Trạng thái PostgreSQL
        public bool IsDatabaseUp { get; set; }
        public long DatabaseLatencyMs { get; set; }
        public string DatabaseStatusText => IsDatabaseUp ? $"Hoạt động ({DatabaseLatencyMs} ms)" : "Mất kết nối";

        // 2. Trạng thái Redis Distributed Cache
        public bool IsRedisUp { get; set; }
        public long RedisLatencyMs { get; set; }
        public string RedisStatusText => IsRedisUp ? $"Hoạt động ({RedisLatencyMs} ms)" : "Fallback MemoryCache";

        // 3. Tài nguyên Máy chủ & Tiến trình (RAM)
        public double MemoryUsageMb { get; set; }
        public double GcHeapMemoryMb { get; set; }
        public double TotalAvailableMemoryMb { get; set; }
        public double MemoryUsagePercent { get; set; }
        public string UptimeDisplay { get; set; } = string.Empty;
        public double RequestsPerMinute { get; set; }
        public double AverageResponseMs { get; set; }
        public long TotalRequestsSinceStart { get; set; }
        public string CapturedAtVietnam { get; set; } = string.Empty;

        // 4. Bộ nhớ Lưu trữ (Ổ đĩa: Có / Đã sử dụng / Còn lại)
        public bool IsDiskInfoAvailable { get; set; }
        public string DiskDriveName { get; set; } = "--";
        public double DiskTotalGb { get; set; }
        public double DiskUsedGb { get; set; }
        public double DiskFreeGb { get; set; }
        public double DiskUsedPercent { get; set; }

        // 5. Dung lượng thư mục Logs cục bộ & Log giải nén tạm từ Drive
        public int TotalLogFilesCount { get; set; }
        public double TotalLogsSizeMb { get; set; }
        public int RestoredTempLogsCount { get; set; }
        public double RestoredTempLogsSizeMb { get; set; }

        // 6. Giám sát RAM tổng hợp tất cả container (App .NET, Redis, Nginx)
        public ContainerRamSummaryDto ContainerRam { get; set; } = new();
    }

    public class ContainerRamSummaryDto
    {
        public double TotalContainersRamMb { get; set; }
        public double TotalContainersLimitMb { get; set; }
        public double HostMemoryBudgetMb { get; set; } = 1024.0;
        public double HostUsedMemoryMb { get; set; }
        public double TotalBudgetUsagePercent { get; set; }
        public int MeasuredContainersCount { get; set; }
        public bool HasFreshHostSnapshot { get; set; }
        public string? HostSnapshotCapturedAtVietnam { get; set; }
        public string CapturedAtVietnam { get; set; } = string.Empty;
        public List<ContainerRamMetricDto> Containers { get; set; } = new();
    }

    public class ContainerRamMetricDto
    {
        public string Key { get; set; } = string.Empty; // "dotnet_app" | "redis" | "nginx"
        public string DisplayName { get; set; } = string.Empty;
        public string ContainerName { get; set; } = string.Empty;
        public string IconClass { get; set; } = "bi-box-seam";
        public string AccentColor { get; set; } = "primary";
        public bool IsMeasured { get; set; }
        public bool IsAvailable { get; set; }
        public double MemoryUsageMb { get; set; }
        public double MemoryLimitMb { get; set; }
        public double UsagePercent { get; set; }
        public double CpuPercent { get; set; }
        public string DataSource { get; set; } = string.Empty;
        public string DetailNote { get; set; } = string.Empty;
        public string StatusLevel { get; set; } = "HEALTHY"; // HEALTHY | WARNING | CRITICAL | OFFLINE | UNCONFIGURED
    }

    public class RestoredDriveLogItemDto
    {
        public long CloudMediaFileId { get; set; }
        public string OriginalArchiveName { get; set; } = string.Empty;
        public string RestoredFileName { get; set; } = string.Empty;
        public long FileSizeBytes { get; set; }
        public double FileSizeKb => Math.Round(FileSizeBytes / 1024.0, 1);
        public DateTime RestoredAtUtc { get; set; }
        public DateTime ExpiresAtUtc { get; set; }
        public int RemainingSeconds => Math.Max(0, (int)Math.Ceiling((ExpiresAtUtc - DateTime.UtcNow).TotalSeconds));
        public string? RestoredBy { get; set; }
    }

    public class HourlyLogStatPointDto
    {
        public int Hour { get; set; }
        public string Label => $"{Hour:D2}:00";
        public int InfoCount { get; set; }
        public int WarningCount { get; set; }
        public int ErrorCount { get; set; }
    }

    public class SystemLogsViewModel
    {
        public const string Last7DaysFileKey = "__LAST_7_DAYS__";

        // Bộ lọc tìm kiếm
        public List<string> AvailableLogFiles { get; set; } = new();
        public string SelectedFile { get; set; } = Last7DaysFileKey;
        public string SelectedSource { get; set; } = "local"; // "local" | "restored"
        public bool IsWeeklyView =>
            string.Equals(SelectedSource, "local", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(SelectedFile, Last7DaysFileKey, StringComparison.OrdinalIgnoreCase);
        public int MatchedWeeklyFilesCount { get; set; }
        public string WeeklyRangeDisplay { get; set; } = string.Empty;
        public RestoredDriveLogItemDto? ActiveRestoredLog { get; set; }
        public string LevelFilter { get; set; } = "ALL";
        public string ModuleFilter { get; set; } = "ALL";
        public string? SearchKeyword { get; set; }
        public TimeSpan? FromTime { get; set; }
        public TimeSpan? ToTime { get; set; }

        // Phân trang
        public int CurrentPage { get; set; } = 1;
        public int PageSize { get; set; } = 50;
        public int TotalPages { get; set; } = 1;
        public int TotalLines { get; set; }
        public int FilteredCount { get; set; }

        // Thống kê nhanh trong tệp Log đang chọn
        public int InfoCount { get; set; }
        public int WarningCount { get; set; }
        public int ErrorCount { get; set; }
        public int FatalCount { get; set; }
        public int AuditCount { get; set; }

        // Sức khỏe hệ thống & Biểu đồ 24h
        public SystemHealthSummaryDto Health { get; set; } = new();
        public List<HourlyLogStatPointDto> HourlyStats { get; set; } = new();
        public Dictionary<string, int> ModuleBreakdown { get; set; } = new();

        // Danh sách dòng log trên trang hiện tại
        public List<LogEntryItem> Entries { get; set; } = new();

        // FEAT-P5-08: Lưu trữ Google Drive, Backjob Log & Đồng bộ Dữ liệu cũ
        public CloudStorageHealthDto? CloudStorageHealth { get; set; }
        public List<CloudMediaSummaryDto> DriveLogUploads { get; set; } = new();
        public List<RestoredDriveLogItemDto> RestoredDriveLogs { get; set; } = new();
        public string DriveLogCronSchedule { get; set; } = "0 2 * * *";
        public bool DriveLogEnabled { get; set; }
        public int LocalRetentionDays { get; set; } = 7;
    }
}