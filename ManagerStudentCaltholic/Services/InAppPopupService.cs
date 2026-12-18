using System.Globalization;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// FEAT-EVT-POPUP (TASK-EVT-02): Engine giải quyết In-App Popup đang hiệu lực &amp; ảnh nền tự động theo Tuần / Mùa (UTC+7),
    /// kết hợp Redis Cache (system:active_popup_config, TTL 60 phút).
    /// </summary>
    public class InAppPopupService : IInAppPopupService
    {
        private static readonly TimeSpan PopupCacheTtl = TimeSpan.FromMinutes(60);

        private readonly ParishDbContext _context;
        private readonly ICacheService _cacheService;
        private readonly ILogger<InAppPopupService> _logger;

        public InAppPopupService(
            ParishDbContext context,
            ICacheService cacheService,
            ILogger<InAppPopupService> logger)
        {
            _context = context;
            _cacheService = cacheService;
            _logger = logger;
        }

        public async Task<CachedPopupConfigDto> GetCachedActivePopupsAsync(CancellationToken ct = default)
        {
            return await _cacheService.GetOrSetAsync(
                CacheKeys.ActivePopupConfig,
                async () =>
                {
                    var activePopups = await _context.InAppPopups
                        .AsNoTracking()
                        .Include(p => p.BackgroundSchedules)
                        .Where(p => p.IsActive)
                        .OrderByDescending(p => p.UpdatedAt ?? p.CreatedAt)
                        .ThenByDescending(p => p.Id)
                        .ToListAsync(ct);

                    var dto = new CachedPopupConfigDto
                    {
                        CachedAtUtc = DateTime.UtcNow,
                        Popups = activePopups.Select(p => new CachedPopupItemDto
                        {
                            Id = p.Id,
                            Title = p.Title,
                            ContentHtml = p.ContentHtml,
                            CtaText = p.CtaText,
                            CtaUrl = p.CtaUrl,
                            TargetAudience = p.TargetAudience,
                            DismissPolicy = p.DismissPolicy,
                            BgScheduleMode = p.BgScheduleMode,
                            DefaultBgCloudFileId = p.DefaultBgCloudFileId,
                            StartDate = p.StartDate,
                            EndDate = p.EndDate,
                            Version = p.Version,
                            IsActive = p.IsActive,
                            Schedules = p.BackgroundSchedules
                                .OrderBy(s => s.SortOrder)
                                .ThenBy(s => s.Id)
                                .Select(s => new CachedPopupScheduleItemDto
                                {
                                    Id = s.Id,
                                    PopupId = s.PopupId,
                                    ScheduleType = s.ScheduleType,
                                    Label = s.Label,
                                    CloudFileId = s.CloudFileId,
                                    StartDate = s.StartDate,
                                    EndDate = s.EndDate,
                                    IsoWeekNumber = s.IsoWeekNumber,
                                    SortOrder = s.SortOrder
                                })
                                .ToList()
                        }).ToList()
                    };

                    _logger.LogDebug("[InAppPopup] Nạp {Count} chiến dịch popup đang bật vào cache.", dto.Popups.Count);
                    return dto;
                },
                PopupCacheTtl,
                ct);
        }

        public async Task<ActivePopupViewDto?> GetActivePopupForRequestAsync(
            bool isInternalStaff,
            bool isPublicLookupPage,
            CancellationToken ct = default)
        {
            var config = await GetCachedActivePopupsAsync(ct);
            if (config.Popups == null || config.Popups.Count == 0)
            {
                return null;
            }

            var vietnamNow = VietnamTimeHelper.Now;
            var todayVn = vietnamNow.Date;
            int isoWeek = ISOWeek.GetWeekOfYear(vietnamNow);
            int isoYear = ISOWeek.GetYear(vietnamNow);

            var matched = config.Popups.FirstOrDefault(p =>
                p.IsActive
                && IsWithinDateWindow(p.StartDate, p.EndDate, todayVn)
                && IsAudienceEligible(p.TargetAudience, isInternalStaff, isPublicLookupPage));

            if (matched == null)
            {
                return null;
            }

            var resolvedBg = ResolveBackground(matched, vietnamNow);

            return new ActivePopupViewDto
            {
                PopupId = matched.Id,
                Title = matched.Title,
                ContentHtml = matched.ContentHtml,
                CtaText = matched.CtaText,
                CtaUrl = matched.CtaUrl,
                TargetAudience = matched.TargetAudience,
                DismissPolicy = matched.DismissPolicy,
                Version = matched.Version,
                ResolvedBgCloudFileId = resolvedBg.CloudFileId,
                ResolvedBgUrl = resolvedBg.BackgroundUrl,
                ActiveBadgeLabel = resolvedBg.BadgeLabel,
                MatchedRuleType = resolvedBg.MatchedRuleType,
                CurrentVietnamDate = todayVn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                CurrentIsoWeekKey = $"{isoYear}-W{isoWeek:D2}"
            };
        }

        public ResolvedBackgroundResult ResolveBackground(CachedPopupItemDto popup, DateTime vietnamNow)
        {
            var vnLocal = VietnamTimeHelper.ToVietnamTime(vietnamNow);
            var todayVn = vnLocal.Date;
            int isoWeek = ISOWeek.GetWeekOfYear(vnLocal);
            string mode = (popup.BgScheduleMode ?? PopupBgScheduleMode.Auto).Trim().ToUpperInvariant();
            var schedules = popup.Schedules ?? new List<CachedPopupScheduleItemDto>();

            // 1. Ưu tiên ảnh theo Tuần (WEEKLY / ROTATE_WEEKLY), trừ khi cấu hình chỉ dùng Mùa hoặc Mặc định
            if (mode != PopupBgScheduleMode.DefaultOnly && mode != PopupBgScheduleMode.Seasonal)
            {
                var weeklySchedules = schedules
                    .Where(s => string.Equals(s.ScheduleType, PopupScheduleType.Weekly, StringComparison.OrdinalIgnoreCase)
                                && s.CloudFileId > 0)
                    .OrderBy(s => s.SortOrder)
                    .ThenBy(s => s.Id)
                    .ToList();

                if (weeklySchedules.Count > 0)
                {
                    var exactWeekMatch = weeklySchedules.FirstOrDefault(s => s.IsoWeekNumber == isoWeek);
                    if (exactWeekMatch != null)
                    {
                        return BuildResolvedResult(
                            exactWeekMatch.CloudFileId,
                            string.IsNullOrWhiteSpace(exactWeekMatch.Label) ? $"Tuần {isoWeek}" : exactWeekMatch.Label,
                            "WEEKLY");
                    }

                    var dateRangeWeekMatch = weeklySchedules.FirstOrDefault(s =>
                        (s.StartDate.HasValue || s.EndDate.HasValue)
                        && IsWithinDateWindow(s.StartDate, s.EndDate, todayVn));

                    if (dateRangeWeekMatch != null)
                    {
                        return BuildResolvedResult(
                            dateRangeWeekMatch.CloudFileId,
                            string.IsNullOrWhiteSpace(dateRangeWeekMatch.Label) ? $"Tuần {isoWeek}" : dateRangeWeekMatch.Label,
                            "WEEKLY");
                    }

                    if (mode == PopupBgScheduleMode.RotateWeekly || mode == PopupBgScheduleMode.Auto)
                    {
                        var unpinnedPool = weeklySchedules
                            .Where(s => !s.IsoWeekNumber.HasValue && !s.StartDate.HasValue && !s.EndDate.HasValue)
                            .ToList();

                        if (unpinnedPool.Count == 0 && mode == PopupBgScheduleMode.RotateWeekly)
                        {
                            unpinnedPool = weeklySchedules;
                        }

                        if (unpinnedPool.Count > 0)
                        {
                            int index = Math.Abs(isoWeek - 1) % unpinnedPool.Count;
                            var rotated = unpinnedPool[index];
                            return BuildResolvedResult(
                                rotated.CloudFileId,
                                string.IsNullOrWhiteSpace(rotated.Label) ? $"Tuần {isoWeek}" : rotated.Label,
                                "ROTATE_WEEKLY");
                        }
                    }
                }
            }

            // 2. Ảnh theo Mùa đang hiệu lực (SEASONAL theo khoảng ngày)
            if (mode != PopupBgScheduleMode.DefaultOnly && mode != PopupBgScheduleMode.Weekly)
            {
                var seasonalMatch = schedules
                    .Where(s => string.Equals(s.ScheduleType, PopupScheduleType.Seasonal, StringComparison.OrdinalIgnoreCase)
                                && s.CloudFileId > 0
                                && IsWithinDateWindow(s.StartDate, s.EndDate, todayVn))
                    .OrderBy(s => s.SortOrder)
                    .ThenBy(s => s.Id)
                    .FirstOrDefault();

                if (seasonalMatch != null)
                {
                    return BuildResolvedResult(
                        seasonalMatch.CloudFileId,
                        seasonalMatch.Label,
                        "SEASONAL");
                }
            }

            // 3. Fallback về ảnh mặc định (DefaultBgCloudFileId) — không bao giờ lỗi ảnh trống
            if (popup.DefaultBgCloudFileId.HasValue && popup.DefaultBgCloudFileId.Value > 0)
            {
                return BuildResolvedResult(popup.DefaultBgCloudFileId.Value, null, "DEFAULT");
            }

            return new ResolvedBackgroundResult
            {
                CloudFileId = null,
                BackgroundUrl = null,
                BadgeLabel = null,
                MatchedRuleType = "NONE"
            };
        }

        public Task InvalidateCacheAsync(CancellationToken ct = default)
        {
            return _cacheService.InvalidateActivePopupCacheAsync(ct);
        }

        private static ResolvedBackgroundResult BuildResolvedResult(long cloudFileId, string? badgeLabel, string ruleType)
        {
            return new ResolvedBackgroundResult
            {
                CloudFileId = cloudFileId,
                BackgroundUrl = $"/media/{cloudFileId}",
                BadgeLabel = string.IsNullOrWhiteSpace(badgeLabel) ? null : badgeLabel.Trim(),
                MatchedRuleType = ruleType
            };
        }

        private static bool IsWithinDateWindow(DateTime? startDate, DateTime? endDate, DateTime todayVn)
        {
            if (startDate.HasValue && todayVn < startDate.Value.Date)
            {
                return false;
            }

            if (endDate.HasValue && todayVn > endDate.Value.Date)
            {
                return false;
            }

            return true;
        }

        private static bool IsAudienceEligible(string? audience, bool isInternalStaff, bool isPublicLookupPage)
        {
            var normalized = (audience ?? PopupTargetAudience.All).Trim().ToUpperInvariant();
            return normalized switch
            {
                PopupTargetAudience.InternalOnly => isInternalStaff,
                PopupTargetAudience.PublicTraCuu => isPublicLookupPage || !isInternalStaff,
                _ => true
            };
        }
    }
}
