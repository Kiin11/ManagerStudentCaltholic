namespace ManagerStudentCaltholic.Models.Options
{
    /// <summary>
    /// Cấu hình giám sát RAM toàn bộ các container (App .NET, Redis, Nginx) trên Admin System Health Dashboard.
    /// </summary>
    public class ContainerMonitoringOptions
    {
        public const string SectionName = "ContainerMonitoring";

        /// <summary>
        /// Đường dẫn file JSON snapshot do host cron (scripts/check-containers-ram.sh --output ...) xuất định kỳ.
        /// Không cần gắn /var/run/docker.sock vào container web (đảm bảo nguyên tắc least-privilege).
        /// </summary>
        public string StatsSnapshotFilePath { get; set; } = "logs/container-ram-stats.json";

        /// <summary>
        /// Ngưỡng tuổi tối đa (phút) để coi dữ liệu snapshot từ host vẫn còn mới (live).
        /// </summary>
        public int SnapshotMaxAgeMinutes { get; set; } = 5;

        /// <summary>
        /// Tùy chọn: URL read-only Docker Socket Proxy (VD: http://docker-proxy:2375) nếu hạ tầng có triển khai.
        /// </summary>
        public string? DockerApiBaseUrl { get; set; }

        /// <summary>
        /// Tùy chọn: URL nội bộ Nginx stub_status (VD: http://nginx:8081/nginx_status) để đo trạng thái kết nối Nginx.
        /// </summary>
        public string? NginxStubStatusUrl { get; set; }

        /// <summary>
        /// Tổng hạn mức RAM dự kiến của VM/Host (mặc định 1024 MB cho Azure B2ats v2 1 GiB RAM).
        /// </summary>
        public double HostMemoryBudgetMb { get; set; } = 1024.0;
    }
}
