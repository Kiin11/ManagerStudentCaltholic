using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;

namespace ManagerStudentCaltholic.Models.ViewModels
{
    public class PopupManagerViewModel
    {
        public List<PopupAdminListItemVm> Popups { get; set; } = new();
        public List<CloudMediaSummaryDto> BannerGallery { get; set; } = new();
        public DateTime CurrentVietnamNow { get; set; }
        public int CurrentIsoWeek { get; set; }
    }

    public class PopupAdminListItemVm
    {
        public long Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? ContentHtml { get; set; }
        public string? CtaText { get; set; }
        public string? CtaUrl { get; set; }
        public string TargetAudience { get; set; } = PopupTargetAudience.All;
        public string DismissPolicy { get; set; } = PopupDismissPolicy.OncePerDay;
        public string BgScheduleMode { get; set; } = PopupBgScheduleMode.Auto;
        public string PriorityLevel { get; set; } = PopupPriorityLevel.Medium;
        public long? DefaultBgCloudFileId { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public int Version { get; set; } = 1;
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
        public ResolvedBackgroundResult CurrentPreview { get; set; } = new();
        public List<PopupScheduleAdminItemVm> Schedules { get; set; } = new();
    }

    public class PopupScheduleAdminItemVm
    {
        public long Id { get; set; }
        public long PopupId { get; set; }
        public string ScheduleType { get; set; } = PopupScheduleType.Seasonal;
        public string? Label { get; set; }
        public long CloudFileId { get; set; }
        public string ImageUrl => $"/media/{CloudFileId}";
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public int? IsoWeekNumber { get; set; }
        public int SortOrder { get; set; }
    }
}
