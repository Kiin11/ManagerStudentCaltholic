using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using ManagerStudentCaltholic.Interface.Models;

namespace ManagerStudentCaltholic.Models.Entities
{
    public static class PopupTargetAudience
    {
        public const string All = "ALL";
        public const string InternalOnly = "INTERNAL_ONLY";
        public const string PublicTraCuu = "PUBLIC_TRACUU";
    }

    public static class PopupDismissPolicy
    {
        public const string OncePerDay = "ONCE_PER_DAY";
        public const string OncePerWeek = "ONCE_PER_WEEK";
        public const string OncePerCampaign = "ONCE_PER_CAMPAIGN";
    }

    public static class PopupBgScheduleMode
    {
        public const string Auto = "AUTO";
        public const string Seasonal = "SEASONAL";
        public const string Weekly = "WEEKLY";
        public const string RotateWeekly = "ROTATE_WEEKLY";
        public const string DefaultOnly = "DEFAULT_ONLY";
    }

    public static class PopupScheduleType
    {
        public const string Seasonal = "SEASONAL";
        public const string Weekly = "WEEKLY";
    }

    public static class PopupPriorityLevel
    {
        public const string Critical = "CRITICAL";
        public const string High = "HIGH";
        public const string Medium = "MEDIUM";
        public const string Low = "LOW";

        /// <summary>
        /// Thứ tự ưu tiên hiển thị: CRITICAL (1) -> HIGH (2) -> MEDIUM (3) -> LOW (4).
        /// </summary>
        public static int GetSortRank(string? priority) =>
            (priority ?? Medium).Trim().ToUpperInvariant() switch
            {
                Critical => 1,
                High => 2,
                Medium => 3,
                Low => 4,
                _ => 3
            };

        public static string Normalize(string? priority) =>
            (priority ?? Medium).Trim().ToUpperInvariant() switch
            {
                Critical => Critical,
                High => High,
                Low => Low,
                _ => Medium
            };

        public static string GetVietnameseLabel(string? priority) =>
            Normalize(priority) switch
            {
                Critical => "Khẩn cấp",
                High => "Cao",
                Low => "Thấp",
                _ => "Trung bình"
            };
    }

    /// <summary>
    /// FEAT-EVT-POPUP (TASK-EVT-01): Cấu hình chiến dịch In-App Popup Banner sự kiện.
    /// </summary>
    [Table("InAppPopups")]
    public class InAppPopup : ISoftDelete
    {
        [Key]
        public long Id { get; set; }

        [Required, MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        public string? ContentHtml { get; set; }

        [MaxLength(100)]
        public string? CtaText { get; set; }

        [MaxLength(500)]
        public string? CtaUrl { get; set; }

        [Required, MaxLength(30)]
        public string TargetAudience { get; set; } = PopupTargetAudience.All;

        [Required, MaxLength(30)]
        public string DismissPolicy { get; set; } = PopupDismissPolicy.OncePerDay;

        [Required, MaxLength(30)]
        public string BgScheduleMode { get; set; } = PopupBgScheduleMode.Auto;

        [Required, MaxLength(20)]
        public string PriorityLevel { get; set; } = PopupPriorityLevel.Medium;

        public long? DefaultBgCloudFileId { get; set; }

        [ForeignKey(nameof(DefaultBgCloudFileId))]
        public CloudMediaFile? DefaultBgCloudFile { get; set; }

        public DateTime? StartDate { get; set; }

        public DateTime? EndDate { get; set; }

        public int Version { get; set; } = 1;

        public bool IsActive { get; set; } = false;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        [MaxLength(100)]
        public string? UpdatedBy { get; set; }

        public bool IsDeleted { get; set; } = false;

        public DateTime? DeletedAt { get; set; }

        public ICollection<InAppPopupBackgroundSchedule> BackgroundSchedules { get; set; }
            = new List<InAppPopupBackgroundSchedule>();
    }

    /// <summary>
    /// FEAT-EVT-POPUP (TASK-EVT-01): Lịch ảnh nền tự động thay đổi theo Mùa (SEASONAL) hoặc theo Tuần (WEEKLY).
    /// </summary>
    [Table("InAppPopupBackgroundSchedules")]
    public class InAppPopupBackgroundSchedule
    {
        [Key]
        public long Id { get; set; }

        public long PopupId { get; set; }

        [ForeignKey(nameof(PopupId))]
        public InAppPopup Popup { get; set; } = null!;

        [Required, MaxLength(20)]
        public string ScheduleType { get; set; } = PopupScheduleType.Seasonal;

        [MaxLength(120)]
        public string? Label { get; set; }

        public long CloudFileId { get; set; }

        [ForeignKey(nameof(CloudFileId))]
        public CloudMediaFile? CloudFile { get; set; }

        public DateTime? StartDate { get; set; }

        public DateTime? EndDate { get; set; }

        public int? IsoWeekNumber { get; set; }

        public int SortOrder { get; set; } = 0;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
