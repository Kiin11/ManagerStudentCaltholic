using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.Options;
using ManagerStudentCaltholic.Models.ViewModels;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// Thu thập và hợp nhất thông số RAM của tất cả container cốt lõi (App .NET, Redis, Nginx) theo mô hình an toàn:
    /// 1. Ưu tiên dữ liệu đo chuẩn `docker stats` từ file snapshot read-only của host (nếu mới trong vòng SnapshotMaxAgeMinutes).
    /// 2. Luôn bổ sung/dự phòng bằng probe trực tiếp nội bộ:
    ///    - App .NET: Linux cgroup v2/v1 (memory.current/memory.max) + WorkingSet64 + Managed GC Heap.
    ///    - Redis: Lệnh `INFO memory` qua IConnectionMultiplexer sẵn có (used_memory_rss, used_memory, maxmemory, peak).
    ///    - Nginx: Host snapshot `docker stats` + tùy chọn HTTP probe Nginx stub_status (Active connections).
    /// </summary>
    public class ContainerRamMonitoringService : IContainerRamMonitoringService
    {
        private const double BytesPerMb = 1024.0 * 1024.0;
        private const long CgroupUnlimitedThresholdBytes = 1L << 50; // >= 1 PiB coi là không giới hạn trên cgroup v1

        private static readonly JsonSerializerOptions SnapshotJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private static readonly Regex NginxActiveConnRegex = new(
            @"Active\s+connections:\s*(\d+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private readonly IWebHostEnvironment _env;
        private readonly ContainerMonitoringOptions _options;
        private readonly SystemMetricsCollector? _metricsCollector;
        private readonly IConnectionMultiplexer? _redisMultiplexer;
        private readonly IHttpClientFactory? _httpClientFactory;
        private readonly ILogger<ContainerRamMonitoringService> _logger;

        public ContainerRamMonitoringService(
            IWebHostEnvironment env,
            IOptions<ContainerMonitoringOptions> options,
            ILogger<ContainerRamMonitoringService> logger,
            SystemMetricsCollector? metricsCollector = null,
            IConnectionMultiplexer? redisMultiplexer = null,
            IHttpClientFactory? httpClientFactory = null)
        {
            _env = env;
            _options = options.Value ?? new ContainerMonitoringOptions();
            _logger = logger;
            _metricsCollector = metricsCollector;
            _redisMultiplexer = redisMultiplexer;
            _httpClientFactory = httpClientFactory;
        }

        public async Task<ContainerRamSummaryDto> GetContainerRamSummaryAsync(CancellationToken cancellationToken = default)
        {
            var summary = new ContainerRamSummaryDto
            {
                HostMemoryBudgetMb = _options.HostMemoryBudgetMb > 0 ? _options.HostMemoryBudgetMb : 1024.0,
                CapturedAtVietnam = VietnamTimeHelper.Now.ToString("HH:mm:ss dd/MM/yyyy")
            };

            // 1. Đọc snapshot từ host (scripts/check-containers-ram.sh --output ...) nếu có
            var snapshot = await TryReadHostSnapshotAsync(cancellationToken);
            summary.HasFreshHostSnapshot = snapshot.IsFresh;
            summary.HostSnapshotCapturedAtVietnam = snapshot.CapturedAtUtc.HasValue
                ? VietnamTimeHelper.ToVietnamTime(snapshot.CapturedAtUtc.Value).ToString("HH:mm:ss dd/MM/yyyy")
                : null;

            if (snapshot.HostTotalMb > 0)
            {
                summary.HostMemoryBudgetMb = Math.Round(snapshot.HostTotalMb, 1);
                summary.HostUsedMemoryMb = Math.Round(snapshot.HostUsedMb, 1);
            }

            // 2. Đo trực tiếp App .NET, Redis và Nginx song song
            var dotnetTask = Task.Run(() => CollectDotNetMetric(snapshot), cancellationToken);
            var redisTask = CollectRedisMetricAsync(snapshot, cancellationToken);
            var nginxTask = CollectNginxMetricAsync(snapshot, cancellationToken);

            await Task.WhenAll(dotnetTask, redisTask, nginxTask);

            var containers = new List<ContainerRamMetricDto>(4)
            {
                dotnetTask.Result,
                redisTask.Result,
                nginxTask.Result
            };

            // Đính kèm thêm container khác nếu host snapshot có (VD: postgres local)
            if (snapshot.Containers.Count > 0)
            {
                foreach (var extra in snapshot.Containers)
                {
                    if (extra.Key is not ("dotnet_app" or "redis" or "nginx"))
                    {
                        containers.Add(extra);
                    }
                }
            }

            summary.Containers = containers;
            summary.MeasuredContainersCount = containers.Count(c => c.IsMeasured);
            summary.TotalContainersRamMb = Math.Round(containers.Where(c => c.IsMeasured).Sum(c => c.MemoryUsageMb), 1);
            summary.TotalContainersLimitMb = Math.Round(containers.Where(c => c.MemoryLimitMb > 0).Sum(c => c.MemoryLimitMb), 1);
            summary.TotalBudgetUsagePercent = summary.HostMemoryBudgetMb > 0
                ? Math.Min(100.0, Math.Round((summary.TotalContainersRamMb / summary.HostMemoryBudgetMb) * 100.0, 1))
                : 0.0;

            return summary;
        }

        private ContainerRamMetricDto CollectDotNetMetric(HostSnapshotReadResult snapshot)
        {
            var metric = new ContainerRamMetricDto
            {
                Key = "dotnet_app",
                DisplayName = "App .NET (MVC)",
                IconClass = "bi-window-stack",
                AccentColor = "primary"
            };

            double workingSetMb;
            double gcHeapMb;
            double runtimeAvailMb;

            if (_metricsCollector != null)
            {
                var (ws, gc, avail, _) = _metricsCollector.GetDetailedMemoryMetrics();
                workingSetMb = ws;
                gcHeapMb = gc;
                runtimeAvailMb = avail;
            }
            else
            {
                using var proc = Process.GetCurrentProcess();
                workingSetMb = Math.Round(proc.WorkingSet64 / BytesPerMb, 1);
                gcHeapMb = Math.Round(GC.GetTotalMemory(false) / BytesPerMb, 1);
                var gcInfo = GC.GetGCMemoryInfo();
                runtimeAvailMb = gcInfo.TotalAvailableMemoryBytes > 0
                    ? Math.Round(gcInfo.TotalAvailableMemoryBytes / BytesPerMb, 1)
                    : 0;
            }

            var snapItem = FindSnapshotContainer(snapshot, "dotnet_app");
            if (snapshot.IsFresh && snapItem != null && snapItem.IsMeasured)
            {
                metric.ContainerName = snapItem.ContainerName;
                metric.IsMeasured = true;
                metric.IsAvailable = snapItem.IsAvailable;
                metric.MemoryUsageMb = snapItem.MemoryUsageMb;
                metric.MemoryLimitMb = snapItem.MemoryLimitMb > 0 ? snapItem.MemoryLimitMb : runtimeAvailMb;
                metric.UsagePercent = ComputePercent(metric.MemoryUsageMb, metric.MemoryLimitMb);
                metric.CpuPercent = snapItem.CpuPercent;
                metric.DataSource = "docker-stats";
                metric.DetailNote = $"WorkingSet: {workingSetMb:0.0} MB • GC Heap: {gcHeapMb:0.0} MB";
                metric.StatusLevel = ResolveStatusLevel(metric.UsagePercent, metric.IsAvailable);
                return metric;
            }

            // Native Linux cgroup v2/v1 (khớp docker stats ngay bên trong container)
            var (cgroupOk, cgroupUsageMb, cgroupLimitMb) = TryReadLinuxCgroupMemory();
            metric.ContainerName = Environment.MachineName;
            metric.IsMeasured = true;
            metric.IsAvailable = true;
            metric.MemoryUsageMb = cgroupOk ? cgroupUsageMb : workingSetMb;
            metric.MemoryLimitMb = cgroupOk && cgroupLimitMb > 0 ? cgroupLimitMb : runtimeAvailMb;
            metric.UsagePercent = ComputePercent(metric.MemoryUsageMb, metric.MemoryLimitMb);
            metric.DataSource = cgroupOk ? "cgroup+dotnet" : "dotnet-process";
            metric.DetailNote = cgroupOk
                ? $"WorkingSet: {workingSetMb:0.0} MB • GC Heap: {gcHeapMb:0.0} MB"
                : $"GC Heap: {gcHeapMb:0.0} MB (Local/Host Process)";
            metric.StatusLevel = ResolveStatusLevel(metric.UsagePercent, true);
            return metric;
        }

        private async Task<ContainerRamMetricDto> CollectRedisMetricAsync(
            HostSnapshotReadResult snapshot,
            CancellationToken cancellationToken)
        {
            var metric = new ContainerRamMetricDto
            {
                Key = "redis",
                DisplayName = "Redis Cache",
                IconClass = "bi-lightning-charge-fill",
                AccentColor = "danger"
            };

            RedisMemoryInfoParsed? redisInfo = null;
            if (_redisMultiplexer != null && _redisMultiplexer.IsConnected)
            {
                try
                {
                    var db = _redisMultiplexer.GetDatabase();
                    var rawInfo = await db.ExecuteAsync("INFO", "memory").WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
                    if (!rawInfo.IsNull)
                    {
                        redisInfo = ParseRedisMemoryInfo(rawInfo.ToString());
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Không đọc được Redis INFO memory.");
                }
            }

            var snapItem = FindSnapshotContainer(snapshot, "redis");
            if (snapshot.IsFresh && snapItem != null && snapItem.IsMeasured)
            {
                metric.ContainerName = snapItem.ContainerName;
                metric.IsMeasured = true;
                metric.IsAvailable = snapItem.IsAvailable;
                metric.MemoryUsageMb = snapItem.MemoryUsageMb;
                metric.MemoryLimitMb = snapItem.MemoryLimitMb > 0
                    ? snapItem.MemoryLimitMb
                    : (redisInfo?.MaxMemoryMb > 0 ? redisInfo.Value.MaxMemoryMb : 128.0);
                metric.UsagePercent = ComputePercent(metric.MemoryUsageMb, metric.MemoryLimitMb);
                metric.CpuPercent = snapItem.CpuPercent;
                metric.DataSource = "docker-stats";
                metric.DetailNote = redisInfo.HasValue
                    ? $"Allocator: {redisInfo.Value.UsedMemoryMb:0.0} MB • Peak: {redisInfo.Value.PeakMemoryMb:0.0} MB" +
                      (redisInfo.Value.MaxMemoryMb > 0 ? $" • maxmemory: {redisInfo.Value.MaxMemoryMb:0.#} MB" : string.Empty)
                    : "Đo từ Docker host snapshot";
                metric.StatusLevel = ResolveStatusLevel(metric.UsagePercent, metric.IsAvailable);
                return metric;
            }

            if (redisInfo.HasValue && (redisInfo.Value.RssMemoryMb > 0 || redisInfo.Value.UsedMemoryMb > 0))
            {
                var info = redisInfo.Value;
                metric.ContainerName = "redis";
                metric.IsMeasured = true;
                metric.IsAvailable = true;
                metric.MemoryUsageMb = info.RssMemoryMb > 0 ? info.RssMemoryMb : info.UsedMemoryMb;
                metric.MemoryLimitMb = info.MaxMemoryMb > 0
                    ? info.MaxMemoryMb
                    : (info.TotalSystemMemoryMb > 0 ? info.TotalSystemMemoryMb : 128.0);
                metric.UsagePercent = ComputePercent(metric.MemoryUsageMb, metric.MemoryLimitMb);
                metric.DataSource = "redis-info";
                metric.DetailNote = $"Data: {info.UsedMemoryMb:0.0} MB • Peak: {info.PeakMemoryMb:0.0} MB • Frag: {info.FragmentationRatio:0.00}x";
                metric.StatusLevel = ResolveStatusLevel(metric.UsagePercent, true);
                return metric;
            }

            if (snapItem != null && snapItem.IsMeasured)
            {
                return BuildStaleSnapshotMetric(metric, snapItem);
            }

            metric.ContainerName = "redis";
            metric.IsMeasured = false;
            metric.IsAvailable = false;
            metric.DataSource = "unavailable";
            metric.DetailNote = "Redis chưa kết nối (đang chạy Fallback MemoryCache)";
            metric.StatusLevel = "OFFLINE";
            return metric;
        }

        private async Task<ContainerRamMetricDto> CollectNginxMetricAsync(
            HostSnapshotReadResult snapshot,
            CancellationToken cancellationToken)
        {
            var metric = new ContainerRamMetricDto
            {
                Key = "nginx",
                DisplayName = "Nginx Proxy",
                IconClass = "bi-diagram-3-fill",
                AccentColor = "success"
            };

            int? activeConnections = await TryProbeNginxStubStatusAsync(cancellationToken);

            var snapItem = FindSnapshotContainer(snapshot, "nginx");
            if (snapshot.IsFresh && snapItem != null && snapItem.IsMeasured)
            {
                metric.ContainerName = snapItem.ContainerName;
                metric.IsMeasured = true;
                metric.IsAvailable = snapItem.IsAvailable;
                metric.MemoryUsageMb = snapItem.MemoryUsageMb;
                metric.MemoryLimitMb = snapItem.MemoryLimitMb;
                metric.UsagePercent = ComputePercent(metric.MemoryUsageMb, metric.MemoryLimitMb);
                metric.CpuPercent = snapItem.CpuPercent;
                metric.DataSource = "docker-stats";
                metric.DetailNote = activeConnections.HasValue
                    ? $"Active connections: {activeConnections.Value} • Đo từ Docker host"
                    : "Đo chuẩn RSS từ Docker host snapshot";
                metric.StatusLevel = ResolveStatusLevel(metric.UsagePercent, metric.IsAvailable);
                return metric;
            }

            if (snapItem != null && snapItem.IsMeasured)
            {
                var stale = BuildStaleSnapshotMetric(metric, snapItem);
                if (activeConnections.HasValue)
                {
                    stale.DetailNote = $"Active conn: {activeConnections.Value} • {stale.DetailNote}";
                }
                return stale;
            }

            metric.ContainerName = "nginx";
            metric.IsMeasured = false;
            metric.IsAvailable = activeConnections.HasValue;
            metric.DataSource = activeConnections.HasValue ? "nginx-stub" : "not-configured";
            metric.DetailNote = activeConnections.HasValue
                ? $"Nginx UP ({activeConnections.Value} kết nối) • Chạy scripts/check-containers-ram.sh --output trên host để lấy RAM"
                : "Chạy cron scripts/check-containers-ram.sh --output /path/logs/container-ram-stats.json trên VM để đo RAM Nginx";
            metric.StatusLevel = activeConnections.HasValue ? "HEALTHY" : "UNCONFIGURED";
            return metric;
        }

        private async Task<int?> TryProbeNginxStubStatusAsync(CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(_options.NginxStubStatusUrl) || _httpClientFactory == null)
                return null;

            if (!Uri.TryCreate(_options.NginxStubStatusUrl.Trim(), UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return null;
            }

            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromMilliseconds(1500));

                var client = _httpClientFactory.CreateClient("ContainerMonitoring");
                using var response = await client.GetAsync(uri, cts.Token);
                if (!response.IsSuccessStatusCode)
                    return null;

                var body = await response.Content.ReadAsStringAsync(cts.Token);
                var (ok, active) = ParseNginxStubStatus(body);
                return ok ? active : null;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Không kết nối được Nginx stub_status tại {Url}", uri);
                return null;
            }
        }

        private async Task<HostSnapshotReadResult> TryReadHostSnapshotAsync(CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(_options.StatsSnapshotFilePath))
                return HostSnapshotReadResult.Empty;

            try
            {
                var resolvedPath = Path.IsPathRooted(_options.StatsSnapshotFilePath)
                    ? _options.StatsSnapshotFilePath
                    : Path.Combine(_env.ContentRootPath, _options.StatsSnapshotFilePath);

                if (!File.Exists(resolvedPath))
                    return HostSnapshotReadResult.Empty;

                var fileInfo = new FileInfo(resolvedPath);
                if (fileInfo.Length == 0 || fileInfo.Length > 256 * 1024)
                    return HostSnapshotReadResult.Empty;

                var json = await File.ReadAllTextAsync(resolvedPath, cancellationToken);
                var maxAge = TimeSpan.FromMinutes(Math.Max(1, _options.SnapshotMaxAgeMinutes));
                return ParseSnapshotJson(json, DateTime.UtcNow, maxAge);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Không đọc được file snapshot container RAM.");
                return HostSnapshotReadResult.Empty;
            }
        }

        private static ContainerRamMetricDto? FindSnapshotContainer(HostSnapshotReadResult snapshot, string canonicalKey)
        {
            return snapshot.Containers.FirstOrDefault(c =>
                string.Equals(c.Key, canonicalKey, StringComparison.OrdinalIgnoreCase));
        }

        private static ContainerRamMetricDto BuildStaleSnapshotMetric(
            ContainerRamMetricDto template,
            ContainerRamMetricDto staleSnap)
        {
            template.ContainerName = staleSnap.ContainerName;
            template.IsMeasured = true;
            template.IsAvailable = staleSnap.IsAvailable;
            template.MemoryUsageMb = staleSnap.MemoryUsageMb;
            template.MemoryLimitMb = staleSnap.MemoryLimitMb;
            template.UsagePercent = ComputePercent(staleSnap.MemoryUsageMb, staleSnap.MemoryLimitMb);
            template.CpuPercent = staleSnap.CpuPercent;
            template.DataSource = "snapshot-stale";
            template.DetailNote = "Snapshot host đã quá hạn (>5 phút) — kiểm tra cron thu thập";
            template.StatusLevel = "WARNING";
            return template;
        }

        private static (bool Ok, double UsageMb, double LimitMb) TryReadLinuxCgroupMemory()
        {
            if (!OperatingSystem.IsLinux())
                return (false, 0, 0);

            try
            {
                // cgroup v2 (Azure Ubuntu 22.04+ / Docker 24+)
                const string v2Current = "/sys/fs/cgroup/memory.current";
                const string v2Max = "/sys/fs/cgroup/memory.max";
                if (File.Exists(v2Current))
                {
                    var curRaw = File.ReadAllText(v2Current);
                    var maxRaw = File.Exists(v2Max) ? File.ReadAllText(v2Max) : null;
                    var parsed = ParseCgroupMemoryValues(curRaw, maxRaw);
                    if (parsed.Ok) return parsed;
                }

                // cgroup v1 fallback
                const string v1Usage = "/sys/fs/cgroup/memory/memory.usage_in_bytes";
                const string v1Limit = "/sys/fs/cgroup/memory/memory.limit_in_bytes";
                if (File.Exists(v1Usage))
                {
                    var curRaw = File.ReadAllText(v1Usage);
                    var maxRaw = File.Exists(v1Limit) ? File.ReadAllText(v1Limit) : null;
                    return ParseCgroupMemoryValues(curRaw, maxRaw);
                }
            }
            catch
            {
                // Bỏ qua nếu môi trường không cho phép đọc cgroup
            }

            return (false, 0, 0);
        }

        // =========================================================================
        // PURE STATIC PARSERS (Dễ dàng kiểm thử bằng unit/property tests)
        // =========================================================================

        public static (bool Ok, double UsageMb, double LimitMb) ParseCgroupMemoryValues(string? currentRaw, string? maxRaw)
        {
            if (string.IsNullOrWhiteSpace(currentRaw) ||
                !long.TryParse(currentRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long curBytes) ||
                curBytes < 0)
            {
                return (false, 0, 0);
            }

            double usageMb = Math.Round(curBytes / BytesPerMb, 1);
            double limitMb = 0;

            if (!string.IsNullOrWhiteSpace(maxRaw))
            {
                var trimmedMax = maxRaw.Trim();
                if (!string.Equals(trimmedMax, "max", StringComparison.OrdinalIgnoreCase) &&
                    long.TryParse(trimmedMax, NumberStyles.Integer, CultureInfo.InvariantCulture, out long maxBytes) &&
                    maxBytes > 0 &&
                    maxBytes < CgroupUnlimitedThresholdBytes)
                {
                    limitMb = Math.Round(maxBytes / BytesPerMb, 1);
                }
            }

            return (true, usageMb, limitMb);
        }

        public readonly record struct RedisMemoryInfoParsed(
            double UsedMemoryMb,
            double RssMemoryMb,
            double PeakMemoryMb,
            double MaxMemoryMb,
            double TotalSystemMemoryMb,
            double FragmentationRatio);

        public static RedisMemoryInfoParsed ParseRedisMemoryInfo(string? infoText)
        {
            if (string.IsNullOrWhiteSpace(infoText))
                return default;

            long used = 0, rss = 0, peak = 0, max = 0, totalSys = 0;
            double frag = 1.0;

            foreach (var rawLine in infoText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#') continue;

                int colonIdx = line.IndexOf(':');
                if (colonIdx <= 0 || colonIdx >= line.Length - 1) continue;

                var key = line[..colonIdx].Trim();
                var val = line[(colonIdx + 1)..].Trim();

                switch (key)
                {
                    case "used_memory":
                        long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out used);
                        break;
                    case "used_memory_rss":
                        long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out rss);
                        break;
                    case "used_memory_peak":
                        long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out peak);
                        break;
                    case "maxmemory":
                        long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out max);
                        break;
                    case "total_system_memory":
                        long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out totalSys);
                        break;
                    case "mem_fragmentation_ratio":
                        double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out frag);
                        break;
                }
            }

            return new RedisMemoryInfoParsed(
                Math.Round(used / BytesPerMb, 1),
                Math.Round(rss / BytesPerMb, 1),
                Math.Round(peak / BytesPerMb, 1),
                Math.Round(max / BytesPerMb, 1),
                Math.Round(totalSys / BytesPerMb, 1),
                Math.Round(frag, 2));
        }

        public static (bool Ok, int ActiveConnections) ParseNginxStubStatus(string? stubText)
        {
            if (string.IsNullOrWhiteSpace(stubText))
                return (false, 0);

            var match = NginxActiveConnRegex.Match(stubText);
            if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int active))
            {
                return (true, active);
            }

            return (false, 0);
        }

        public static string NormalizeContainerKey(string? containerName)
        {
            var lower = (containerName ?? string.Empty).Trim().ToLowerInvariant();
            if (lower.Contains("nginx") || lower.Contains("proxy"))
                return "nginx";
            if (lower.Contains("redis"))
                return "redis";
            if (lower.Contains("dotnet") || lower.Contains("parish") || lower.Contains("app") || lower.Contains("web"))
                return "dotnet_app";
            if (lower.Contains("postgres") || lower.Contains("pg"))
                return "postgres";
            return string.IsNullOrWhiteSpace(lower) ? "unknown" : lower;
        }

        public static HostSnapshotReadResult ParseSnapshotJson(string? json, DateTime utcNow, TimeSpan maxAge)
        {
            if (string.IsNullOrWhiteSpace(json))
                return HostSnapshotReadResult.Empty;

            try
            {
                var doc = JsonSerializer.Deserialize<HostRamSnapshotPayload>(json, SnapshotJsonOptions);
                if (doc == null || doc.Containers == null)
                    return HostSnapshotReadResult.Empty;

                DateTime? capturedUtc = doc.CapturedAtUtc.HasValue
                    ? (doc.CapturedAtUtc.Value.Kind == DateTimeKind.Unspecified
                        ? DateTime.SpecifyKind(doc.CapturedAtUtc.Value, DateTimeKind.Utc)
                        : doc.CapturedAtUtc.Value.ToUniversalTime())
                    : null;

                bool isFresh = capturedUtc.HasValue && (utcNow - capturedUtc.Value) <= maxAge && (utcNow - capturedUtc.Value) >= TimeSpan.FromMinutes(-5);

                var parsed = new List<ContainerRamMetricDto>(doc.Containers.Count);
                foreach (var item in doc.Containers)
                {
                    if (string.IsNullOrWhiteSpace(item.Name)) continue;

                    string key = NormalizeContainerKey(item.Role ?? item.Name);
                    double usageMb = Math.Max(0, Math.Round(item.MemoryUsageMb, 1));
                    double limitMb = Math.Max(0, Math.Round(item.MemoryLimitMb, 1));
                    double pct = item.UsagePercent > 0
                        ? Math.Min(100.0, Math.Round(item.UsagePercent, 1))
                        : ComputePercent(usageMb, limitMb);

                    parsed.Add(new ContainerRamMetricDto
                    {
                        Key = key,
                        DisplayName = key switch
                        {
                            "dotnet_app" => "App .NET (MVC)",
                            "redis" => "Redis Cache",
                            "nginx" => "Nginx Proxy",
                            "postgres" => "PostgreSQL",
                            _ => item.Name
                        },
                        ContainerName = item.Name.Trim(),
                        IconClass = key switch
                        {
                            "dotnet_app" => "bi-window-stack",
                            "redis" => "bi-lightning-charge-fill",
                            "nginx" => "bi-diagram-3-fill",
                            "postgres" => "bi-database-fill",
                            _ => "bi-box-seam"
                        },
                        AccentColor = key switch
                        {
                            "dotnet_app" => "primary",
                            "redis" => "danger",
                            "nginx" => "success",
                            _ => "secondary"
                        },
                        IsMeasured = true,
                        IsAvailable = item.IsRunning ?? true,
                        MemoryUsageMb = usageMb,
                        MemoryLimitMb = limitMb,
                        UsagePercent = pct,
                        CpuPercent = Math.Max(0, Math.Round(item.CpuPercent, 1)),
                        DataSource = isFresh ? "docker-stats" : "snapshot-stale",
                        DetailNote = item.Status ?? "Đo từ Docker host",
                        StatusLevel = ResolveStatusLevel(pct, item.IsRunning ?? true)
                    });
                }

                return new HostSnapshotReadResult(
                    IsFresh: isFresh,
                    CapturedAtUtc: capturedUtc,
                    HostTotalMb: Math.Max(0, doc.HostTotalMemoryMb),
                    HostUsedMb: Math.Max(0, doc.HostUsedMemoryMb),
                    Containers: parsed);
            }
            catch
            {
                return HostSnapshotReadResult.Empty;
            }
        }

        private static double ComputePercent(double usageMb, double limitMb)
        {
            if (limitMb <= 0 || usageMb <= 0) return 0;
            return Math.Min(100.0, Math.Round((usageMb / limitMb) * 100.0, 1));
        }

        private static string ResolveStatusLevel(double usagePercent, bool isAvailable)
        {
            if (!isAvailable) return "OFFLINE";
            if (usagePercent >= 85.0) return "CRITICAL";
            if (usagePercent >= 70.0) return "WARNING";
            return "HEALTHY";
        }

        public sealed record HostSnapshotReadResult(
            bool IsFresh,
            DateTime? CapturedAtUtc,
            double HostTotalMb,
            double HostUsedMb,
            List<ContainerRamMetricDto> Containers)
        {
            public static readonly HostSnapshotReadResult Empty = new(false, null, 0, 0, new List<ContainerRamMetricDto>());
        }

        private sealed class HostRamSnapshotPayload
        {
            [JsonPropertyName("capturedAtUtc")]
            public DateTime? CapturedAtUtc { get; set; }

            [JsonPropertyName("hostTotalMemoryMb")]
            public double HostTotalMemoryMb { get; set; }

            [JsonPropertyName("hostUsedMemoryMb")]
            public double HostUsedMemoryMb { get; set; }

            [JsonPropertyName("containers")]
            public List<HostRamContainerItem>? Containers { get; set; }
        }

        private sealed class HostRamContainerItem
        {
            [JsonPropertyName("name")]
            public string? Name { get; set; }

            [JsonPropertyName("role")]
            public string? Role { get; set; }

            [JsonPropertyName("memoryUsageMb")]
            public double MemoryUsageMb { get; set; }

            [JsonPropertyName("memoryLimitMb")]
            public double MemoryLimitMb { get; set; }

            [JsonPropertyName("usagePercent")]
            public double UsagePercent { get; set; }

            [JsonPropertyName("cpuPercent")]
            public double CpuPercent { get; set; }

            [JsonPropertyName("isRunning")]
            public bool? IsRunning { get; set; }

            [JsonPropertyName("status")]
            public string? Status { get; set; }
        }
    }
}
