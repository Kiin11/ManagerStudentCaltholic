using ManagerStudentCaltholic.Models.Options;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ManagerStudentCaltholic.Tests;

public class ContainerRamMonitoringTests
{
    private sealed class FakeWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "ManagerStudentCaltholic";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = "Production";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public void ParseCgroupMemoryValues_HandlesCgroupV2NumericLimitAndUnlimitedMax()
    {
        // 150 MiB used / 550 MiB limit
        var bounded = ContainerRamMonitoringService.ParseCgroupMemoryValues(
            (150L * 1024 * 1024).ToString(),
            (550L * 1024 * 1024).ToString());

        Assert.True(bounded.Ok);
        Assert.Equal(150.0, bounded.UsageMb);
        Assert.Equal(550.0, bounded.LimitMb);

        // cgroup v2 "max" -> limit = 0
        var unlimitedV2 = ContainerRamMonitoringService.ParseCgroupMemoryValues(
            (120L * 1024 * 1024).ToString(),
            "max\n");
        Assert.True(unlimitedV2.Ok);
        Assert.Equal(120.0, unlimitedV2.UsageMb);
        Assert.Equal(0.0, unlimitedV2.LimitMb);

        // cgroup v1 huge sentinel (9223372036854771712) -> treated as unlimited (0)
        var unlimitedV1 = ContainerRamMonitoringService.ParseCgroupMemoryValues(
            (96L * 1024 * 1024).ToString(),
            "9223372036854771712");
        Assert.True(unlimitedV1.Ok);
        Assert.Equal(96.0, unlimitedV1.UsageMb);
        Assert.Equal(0.0, unlimitedV1.LimitMb);

        // Invalid input returns Ok = false
        Assert.False(ContainerRamMonitoringService.ParseCgroupMemoryValues("not-a-number", "100").Ok);
        Assert.False(ContainerRamMonitoringService.ParseCgroupMemoryValues("-5", "100").Ok);
    }

    [Fact]
    public void ParseRedisMemoryInfo_ExtractsUsedRssPeakMaxMemoryAndFragmentation()
    {
        const string sampleInfo = """
            # Memory
            used_memory:18874368
            used_memory_human:18.00M
            used_memory_rss:26214400
            used_memory_rss_human:25.00M
            used_memory_peak:31457280
            maxmemory:100663296
            total_system_memory:1073741824
            mem_fragmentation_ratio:1.39
            """;

        var parsed = ContainerRamMonitoringService.ParseRedisMemoryInfo(sampleInfo);

        Assert.Equal(18.0, parsed.UsedMemoryMb);
        Assert.Equal(25.0, parsed.RssMemoryMb);
        Assert.Equal(30.0, parsed.PeakMemoryMb);
        Assert.Equal(96.0, parsed.MaxMemoryMb);
        Assert.Equal(1024.0, parsed.TotalSystemMemoryMb);
        Assert.Equal(1.39, parsed.FragmentationRatio);
    }

    [Fact]
    public void ParseNginxStubStatus_ExtractsActiveConnectionsSafely()
    {
        const string stub = """
            Active connections: 42
            server accepts handled requests
             1200 1200 4500
            Reading: 1 Writing: 3 Waiting: 38
            """;

        var (ok, active) = ContainerRamMonitoringService.ParseNginxStubStatus(stub);
        Assert.True(ok);
        Assert.Equal(42, active);

        Assert.False(ContainerRamMonitoringService.ParseNginxStubStatus("invalid html").Ok);
    }

    [Fact]
    public void ParseSnapshotJson_DetectsFreshVsStaleAndNormalizesAllThreeContainerRoles()
    {
        var now = new DateTime(2026, 12, 27, 15, 0, 0, DateTimeKind.Utc);
        string freshJson = """
            {
              "capturedAtUtc": "2026-12-27T14:59:00Z",
              "hostTotalMemoryMb": 1024.0,
              "hostUsedMemoryMb": 410.5,
              "containers": [
                { "name": "parish-nginx", "role": "nginx", "memoryUsageMb": 18.4, "memoryLimitMb": 128.0, "usagePercent": 14.4, "cpuPercent": 0.2, "isRunning": true },
                { "name": "parish-redis", "role": "redis", "memoryUsageMb": 24.6, "memoryLimitMb": 128.0, "usagePercent": 19.2, "cpuPercent": 0.5, "isRunning": true },
                { "name": "dotnet_app", "role": "dotnet_app", "memoryUsageMb": 162.0, "memoryLimitMb": 550.0, "usagePercent": 29.5, "cpuPercent": 1.8, "isRunning": true }
              ]
            }
            """;

        var fresh = ContainerRamMonitoringService.ParseSnapshotJson(freshJson, now, TimeSpan.FromMinutes(5));
        Assert.True(fresh.IsFresh);
        Assert.Equal(1024.0, fresh.HostTotalMb);
        Assert.Equal(3, fresh.Containers.Count);
        Assert.Contains(fresh.Containers, c => c.Key == "nginx" && c.MemoryUsageMb == 18.4 && c.DataSource == "docker-stats");
        Assert.Contains(fresh.Containers, c => c.Key == "redis" && c.MemoryUsageMb == 24.6 && c.DataSource == "docker-stats");
        Assert.Contains(fresh.Containers, c => c.Key == "dotnet_app" && c.MemoryUsageMb == 162.0 && c.DataSource == "docker-stats");

        // 20 minutes later -> snapshot must be marked stale
        var stale = ContainerRamMonitoringService.ParseSnapshotJson(freshJson, now.AddMinutes(20), TimeSpan.FromMinutes(5));
        Assert.False(stale.IsFresh);
        Assert.All(stale.Containers, c => Assert.Equal("snapshot-stale", c.DataSource));
    }

    [Fact]
    public async Task GetContainerRamSummaryAsync_ReadsFreshSnapshotAndAggregatesAllThreeContainers()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"parish_ram_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var snapFile = Path.Combine(tempDir, "container-ram-stats.json");
            var nowIso = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            await File.WriteAllTextAsync(snapFile, $$"""
                {
                  "capturedAtUtc": "{{nowIso}}",
                  "hostTotalMemoryMb": 1024.0,
                  "hostUsedMemoryMb": 380.0,
                  "containers": [
                    { "name": "nginx", "role": "nginx", "memoryUsageMb": 16.5, "memoryLimitMb": 128.0, "usagePercent": 12.9, "cpuPercent": 0.1, "isRunning": true },
                    { "name": "redis", "role": "redis", "memoryUsageMb": 28.0, "memoryLimitMb": 128.0, "usagePercent": 21.9, "cpuPercent": 0.4, "isRunning": true },
                    { "name": "dotnet_app", "role": "dotnet_app", "memoryUsageMb": 145.5, "memoryLimitMb": 550.0, "usagePercent": 26.5, "cpuPercent": 2.0, "isRunning": true }
                  ]
                }
                """);

            var env = new FakeWebHostEnvironment { ContentRootPath = tempDir };
            var opts = Options.Create(new ContainerMonitoringOptions
            {
                StatsSnapshotFilePath = "container-ram-stats.json",
                SnapshotMaxAgeMinutes = 5,
                HostMemoryBudgetMb = 1024.0
            });

            var svc = new ContainerRamMonitoringService(
                env,
                opts,
                NullLogger<ContainerRamMonitoringService>.Instance,
                new SystemMetricsCollector());

            var summary = await svc.GetContainerRamSummaryAsync();

            Assert.True(summary.HasFreshHostSnapshot);
            Assert.Equal(3, summary.MeasuredContainersCount);
            Assert.Equal(190.0, summary.TotalContainersRamMb);
            Assert.Equal(new[] { "dotnet_app", "redis", "nginx" }, summary.Containers.Select(c => c.Key).ToArray());
            Assert.All(summary.Containers, c =>
            {
                Assert.True(c.IsMeasured);
                Assert.Equal("docker-stats", c.DataSource);
            });
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
