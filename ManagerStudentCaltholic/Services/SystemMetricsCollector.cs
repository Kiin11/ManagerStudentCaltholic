using System.Collections.Concurrent;
using System.Diagnostics;

namespace ManagerStudentCaltholic.Services
{
    public class HourlyTrafficMetric
    {
        public int Hour { get; set; }
        public long TotalRequests;
        public long WarningCount;
        public long ErrorCount;
        public long TotalElapsedMs;
    }

    public class SystemMetricsCollector
    {
        private static readonly DateTime ProcessStartTimeUtc = DateTime.UtcNow;
        private long _totalRequestsCount;
        private long _totalErrorResponsesCount;
        private long _totalElapsedMs;

        // Lưu trữ số lượng request theo từng phút gần nhất để tính Req/phút (Key: minuteEpoch = utcTicks / TicksPerMinute)
        // Performance Optimization: Loại bỏ _hourlyMetrics rò rỉ vô hạn và không cấp phát string mỗi request
        private readonly ConcurrentDictionary<long, long> _minuteBuckets = new();

        public DateTime StartTimeUtc => ProcessStartTimeUtc;
        public TimeSpan Uptime => DateTime.UtcNow - ProcessStartTimeUtc;
        public long TotalRequests => Interlocked.Read(ref _totalRequestsCount);
        public long TotalErrorResponses => Interlocked.Read(ref _totalErrorResponsesCount);

        public double AverageResponseTimeMs
        {
            get
            {
                var reqs = Interlocked.Read(ref _totalRequestsCount);
                if (reqs == 0) return 0;
                return Math.Round(Interlocked.Read(ref _totalElapsedMs) / (double)reqs, 1);
            }
        }

        public void RecordHttpRequest(int statusCode, long elapsedMs)
        {
            Interlocked.Increment(ref _totalRequestsCount);
            Interlocked.Add(ref _totalElapsedMs, elapsedMs);

            if (statusCode >= 500)
            {
                Interlocked.Increment(ref _totalErrorResponsesCount);
            }

            // Cập nhật giỏ theo phút (zero-allocation long key)
            long currentMinute = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute;
            _minuteBuckets.AddOrUpdate(currentMinute, 1, (_, val) => val + 1);

            // Dọn các giỏ phút cũ hơn 15 phút
            if (_minuteBuckets.Count > 20)
            {
                long cutoffMinute = currentMinute - 15;
                foreach (var key in _minuteBuckets.Keys)
                {
                    if (key < cutoffMinute)
                    {
                        _minuteBuckets.TryRemove(key, out _);
                    }
                }
            }
        }

        /// <summary>
        /// Lấy tốc độ Request trung bình mỗi phút trong 5 phút gần nhất
        /// </summary>
        public double GetCurrentRequestsPerMinute()
        {
            long currentMinute = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute;
            long sumLast5Mins = 0;
            for (int i = 0; i < 5; i++)
            {
                if (_minuteBuckets.TryGetValue(currentMinute - i, out long count))
                {
                    sumLast5Mins += count;
                }
            }
            return Math.Round(sumLast5Mins / 5.0, 1);
        }

        /// <summary>
        /// Lấy số lượng RAM tiến trình .NET đang sử dụng (MB)
        /// </summary>
        public double GetProcessMemoryMb()
        {
            using var proc = Process.GetCurrentProcess();
            return Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);
        }

        /// <summary>
        /// Lấy thông tin chi tiết RAM (WorkingSet, Managed GC Heap, Giới hạn RAM khả dụng của máy chủ/container)
        /// </summary>
        public (double WorkingSetMb, double GcHeapMb, double TotalAvailableMb, double UsagePercent) GetDetailedMemoryMetrics()
        {
            using var proc = Process.GetCurrentProcess();
            double workingSetMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);
            double gcHeapMb = Math.Round(GC.GetTotalMemory(forceFullCollection: false) / (1024.0 * 1024.0), 1);

            var gcInfo = GC.GetGCMemoryInfo();
            long totalAvailableBytes = gcInfo.TotalAvailableMemoryBytes;
            double totalAvailableMb = totalAvailableBytes > 0
                ? Math.Round(totalAvailableBytes / (1024.0 * 1024.0), 1)
                : 0;

            double usagePercent = totalAvailableMb > 0
                ? Math.Min(100.0, Math.Round((workingSetMb / totalAvailableMb) * 100.0, 1))
                : 0;

            return (workingSetMb, gcHeapMb, totalAvailableMb, usagePercent);
        }

        /// <summary>
        /// Kiểm tra dung lượng bộ nhớ đĩa (Có / Đã sử dụng / Còn lại) tại phân vùng chứa ứng dụng
        /// </summary>
        public (bool IsAvailable, string DriveName, double TotalGb, double UsedGb, double FreeGb, double UsedPercent) GetDiskStorageMetrics(string contentRootPath)
        {
            try
            {
                var fullPath = string.IsNullOrWhiteSpace(contentRootPath)
                    ? AppContext.BaseDirectory
                    : Path.GetFullPath(contentRootPath);

                var rootPath = Path.GetPathRoot(fullPath);
                if (string.IsNullOrWhiteSpace(rootPath))
                {
                    return (false, "--", 0, 0, 0, 0);
                }

                var drive = new DriveInfo(rootPath);
                if (!drive.IsReady || drive.TotalSize <= 0)
                {
                    return (false, drive.Name, 0, 0, 0, 0);
                }

                const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
                long totalBytes = drive.TotalSize;
                long freeBytes = Math.Max(0, drive.AvailableFreeSpace);
                long usedBytes = Math.Max(0, totalBytes - freeBytes);

                double totalGb = Math.Round(totalBytes / bytesPerGb, 2);
                double freeGb = Math.Round(freeBytes / bytesPerGb, 2);
                double usedGb = Math.Round(usedBytes / bytesPerGb, 2);
                double usedPercent = Math.Min(100.0, Math.Round((usedBytes / (double)totalBytes) * 100.0, 1));

                return (true, drive.Name, totalGb, usedGb, freeGb, usedPercent);
            }
            catch
            {
                return (false, "--", 0, 0, 0, 0);
            }
        }
    }
}