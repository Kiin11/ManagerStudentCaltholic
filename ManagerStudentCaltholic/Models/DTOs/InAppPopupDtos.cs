namespace ManagerStudentCaltholic.Models.DTOs
{
    public class CachedPopupConfigDto
    {
        public List<CachedPopupItemDto> Popups { get; set; } = new();
        public DateTime CachedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class CachedPopupItemDto
    {
        public long Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? ContentHtml { get; set; }
        public string? CtaText { get; set; }
        public string? CtaUrl { get; set; }
        public string TargetAudience { get; set; } = "ALL";
        public string DismissPolicy { get; set; } = "ONCE_PER_DAY";
        public string BgScheduleMode { get; set; } = "AUTO";
        public string PriorityLevel { get; set; } = "MEDIUM";
        public long? DefaultBgCloudFileId { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public int Version { get; set; } = 1;
        public bool IsActive { get; set; }
        public List<CachedPopupScheduleItemDto> Schedules { get; set; } = new();
    }

    public class CachedPopupScheduleItemDto
    {
        public long Id { get; set; }
        public long PopupId { get; set; }
        public string ScheduleType { get; set; } = "SEASONAL";
        public string? Label { get; set; }
        public long CloudFileId { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public int? IsoWeekNumber { get; set; }
        public int SortOrder { get; set; }
    }

    public class ResolvedBackgroundResult
    {
        public long? CloudFileId { get; set; }
        public string? BackgroundUrl { get; set; }
        public string? BadgeLabel { get; set; }
        public string MatchedRuleType { get; set; } = "NONE";
    }

    public class ActivePopupViewDto
    {
        public long PopupId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? ContentHtml { get; set; }
        public string? CtaText { get; set; }
        public string? CtaUrl { get; set; }
        public string TargetAudience { get; set; } = "ALL";
        public string DismissPolicy { get; set; } = "ONCE_PER_DAY";
        public string PriorityLevel { get; set; } = "MEDIUM";
        public int PriorityRank { get; set; } = 3;
        public string PriorityLabel { get; set; } = "Trung bình";
        public int Version { get; set; } = 1;
        public long? ResolvedBgCloudFileId { get; set; }
        public string? ResolvedBgUrl { get; set; }
        public string? ActiveBadgeLabel { get; set; }
        public string MatchedRuleType { get; set; } = "NONE";
        public string CurrentVietnamDate { get; set; } = string.Empty;
        public string CurrentIsoWeekKey { get; set; } = string.Empty;
    }

    public class PopupUpsertRequestDto
    {
        public long? Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? ContentHtml { get; set; }
        public string? CtaText { get; set; }
        public string? CtaUrl { get; set; }
        public string TargetAudience { get; set; } = "ALL";
        public string DismissPolicy { get; set; } = "ONCE_PER_DAY";
        public string BgScheduleMode { get; set; } = "AUTO";
        public string PriorityLevel { get; set; } = "MEDIUM";
        public long? DefaultBgCloudFileId { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public bool IsActive { get; set; }
        public bool IncrementVersion { get; set; }
    }

    public class PopupScheduleUpsertDto
    {
        public long? Id { get; set; }
        public long PopupId { get; set; }
        public string ScheduleType { get; set; } = "SEASONAL";
        public string? Label { get; set; }
        public long? CloudFileId { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public int? IsoWeekNumber { get; set; }
        public int SortOrder { get; set; }
    }
}
