using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Hangfire;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.ViewModels;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ManagerStudentCaltholic.Controllers
{
    [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard}")]
    [Route("Admin/Popups")]
    public class PopupAdminController : Controller
    {
        private const long MaxImageUploadBytes = 10L * 1024 * 1024; // 10 MB

        private static readonly Regex ScriptTagRegex = new(
            @"<script\b[^<]*(?:(?!</script>)<[^<]*)*</script>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex InlineEventHandlerRegex = new(
            @"\son[a-z]+\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private readonly ParishDbContext _context;
        private readonly IInAppPopupService _popupService;
        private readonly IGoogleDriveStorageService _storageService;
        private readonly IImageOptimizationService _imageOptimizer;
        private readonly ILogger<PopupAdminController> _logger;

        public PopupAdminController(
            ParishDbContext context,
            IInAppPopupService popupService,
            IGoogleDriveStorageService storageService,
            IImageOptimizationService imageOptimizer,
            ILogger<PopupAdminController> logger)
        {
            _context = context;
            _popupService = popupService;
            _storageService = storageService;
            _imageOptimizer = imageOptimizer;
            _logger = logger;
        }

        [HttpGet("")]
        public async Task<IActionResult> Index(CancellationToken ct = default)
        {
            var vnNow = VietnamTimeHelper.Now;
            int isoWeek = ISOWeek.GetWeekOfYear(vnNow);

            var popups = await _context.InAppPopups
                .AsNoTracking()
                .Include(p => p.BackgroundSchedules)
                .OrderByDescending(p => p.IsActive)
                .ThenByDescending(p => p.UpdatedAt ?? p.CreatedAt)
                .ThenByDescending(p => p.Id)
                .ToListAsync(ct);

            var bannerGalleryEntities = await _context.CloudMediaFiles
                .AsNoTracking()
                .Where(f => f.Category == CloudMediaCategory.BannerBg)
                .OrderByDescending(f => f.CreatedAt)
                .Take(60)
                .ToListAsync(ct);

            var vm = new PopupManagerViewModel
            {
                CurrentVietnamNow = vnNow,
                CurrentIsoWeek = isoWeek,
                BannerGallery = bannerGalleryEntities.Select(f => new CloudMediaSummaryDto
                {
                    Id = f.Id,
                    Category = f.Category,
                    EntityName = f.EntityName,
                    EntityId = f.EntityId,
                    OriginalFileName = f.OriginalFileName,
                    ContentType = f.ContentType,
                    FileSize = f.FileSize,
                    StorageProvider = f.StorageProvider,
                    ExternalFileId = f.ExternalFileId,
                    DriveFolderPath = f.DriveFolderPath,
                    SyncStatus = f.SyncStatus,
                    CreatedAt = f.CreatedAt,
                    SyncedAt = f.SyncedAt,
                    ProxyUrl = $"/media/{f.Id}"
                }).ToList(),
                Popups = popups.Select(p =>
                {
                    var cachedLike = MapToCachedDto(p);
                    var preview = _popupService.ResolveBackground(cachedLike, vnNow);

                    return new PopupAdminListItemVm
                    {
                        Id = p.Id,
                        Title = p.Title,
                        ContentHtml = p.ContentHtml,
                        CtaText = p.CtaText,
                        CtaUrl = p.CtaUrl,
                        TargetAudience = p.TargetAudience,
                        DismissPolicy = p.DismissPolicy,
                        BgScheduleMode = p.BgScheduleMode,
                        PriorityLevel = PopupPriorityLevel.Normalize(p.PriorityLevel),
                        DefaultBgCloudFileId = p.DefaultBgCloudFileId,
                        StartDate = p.StartDate,
                        EndDate = p.EndDate,
                        Version = p.Version,
                        IsActive = p.IsActive,
                        CreatedAt = p.CreatedAt,
                        UpdatedAt = p.UpdatedAt,
                        UpdatedBy = p.UpdatedBy,
                        CurrentPreview = preview,
                        Schedules = p.BackgroundSchedules
                            .OrderBy(s => s.ScheduleType)
                            .ThenBy(s => s.SortOrder)
                            .ThenBy(s => s.Id)
                            .Select(s => new PopupScheduleAdminItemVm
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
                            }).ToList()
                    };
                })
                .OrderByDescending(p => p.IsActive)
                .ThenBy(p => PopupPriorityLevel.GetSortRank(p.PriorityLevel))
                .ThenBy(p => string.Equals(p.DismissPolicy, PopupDismissPolicy.OncePerDay, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenByDescending(p => p.UpdatedAt ?? p.CreatedAt)
                .ThenByDescending(p => p.Id)
                .ToList()
            };

            return View("~/Views/Admin/PopupManager.cshtml", vm);
        }

        [HttpPost("Save")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Save(
            [FromForm] PopupUpsertRequestDto model,
            IFormFile? defaultBgFile,
            CancellationToken ct = default)
        {
            if (model == null || string.IsNullOrWhiteSpace(model.Title))
            {
                TempData["ErrorMessage"] = "Vui lòng nhập Tiêu đề cho Popup.";
                return RedirectToAction(nameof(Index));
            }

            if (model.StartDate.HasValue && model.EndDate.HasValue && model.StartDate.Value.Date > model.EndDate.Value.Date)
            {
                TempData["ErrorMessage"] = "Ngày bắt đầu chiến dịch không được lớn hơn ngày kết thúc.";
                return RedirectToAction(nameof(Index));
            }

            long? uploadedDefaultBgId = model.DefaultBgCloudFileId;
            if (defaultBgFile != null && defaultBgFile.Length > 0)
            {
                var (ok, media, errorMsg) = await UploadSingleBannerImageAsync(defaultBgFile, model.Id, ct);
                if (!ok || media == null)
                {
                    TempData["ErrorMessage"] = errorMsg ?? "Không thể tải ảnh nền mặc định lên Google Drive.";
                    return RedirectToAction(nameof(Index));
                }

                uploadedDefaultBgId = media.Id;
            }

            var currentUsername = User.Identity?.Name ?? "Admin";
            var sanitizedHtml = SanitizePopupHtml(model.ContentHtml);
            var audience = NormalizeAudience(model.TargetAudience);
            var dismissPolicy = NormalizeDismissPolicy(model.DismissPolicy);
            var bgMode = NormalizeBgMode(model.BgScheduleMode);
            var priorityLevel = PopupPriorityLevel.Normalize(model.PriorityLevel);
            DateTime? startDateUtc = model.StartDate.HasValue
                ? VietnamTimeHelper.NormalizeBusinessDateUtcKind(model.StartDate.Value)
                : null;
            DateTime? endDateUtc = model.EndDate.HasValue
                ? VietnamTimeHelper.NormalizeBusinessDateUtcKind(model.EndDate.Value)
                : null;

            InAppPopup entity;
            if (model.Id.HasValue && model.Id.Value > 0)
            {
                var existing = await _context.InAppPopups.FirstOrDefaultAsync(p => p.Id == model.Id.Value, ct);
                if (existing == null)
                {
                    TempData["ErrorMessage"] = "Không tìm thấy Popup cần cập nhật.";
                    return RedirectToAction(nameof(Index));
                }

                existing.Title = model.Title.Trim();
                existing.ContentHtml = sanitizedHtml;
                existing.CtaText = string.IsNullOrWhiteSpace(model.CtaText) ? null : model.CtaText.Trim();
                existing.CtaUrl = string.IsNullOrWhiteSpace(model.CtaUrl) ? null : model.CtaUrl.Trim();
                existing.TargetAudience = audience;
                existing.DismissPolicy = dismissPolicy;
                existing.BgScheduleMode = bgMode;
                existing.PriorityLevel = priorityLevel;
                existing.DefaultBgCloudFileId = uploadedDefaultBgId is > 0 ? uploadedDefaultBgId : null;
                existing.StartDate = startDateUtc;
                existing.EndDate = endDateUtc;
                existing.IsActive = model.IsActive;
                if (model.IncrementVersion)
                {
                    existing.Version += 1;
                }
                existing.UpdatedAt = DateTime.UtcNow;
                existing.UpdatedBy = currentUsername;
                entity = existing;
            }
            else
            {
                entity = new InAppPopup
                {
                    Title = model.Title.Trim(),
                    ContentHtml = sanitizedHtml,
                    CtaText = string.IsNullOrWhiteSpace(model.CtaText) ? null : model.CtaText.Trim(),
                    CtaUrl = string.IsNullOrWhiteSpace(model.CtaUrl) ? null : model.CtaUrl.Trim(),
                    TargetAudience = audience,
                    DismissPolicy = dismissPolicy,
                    BgScheduleMode = bgMode,
                    PriorityLevel = priorityLevel,
                    DefaultBgCloudFileId = uploadedDefaultBgId is > 0 ? uploadedDefaultBgId : null,
                    StartDate = startDateUtc,
                    EndDate = endDateUtc,
                    Version = 1,
                    IsActive = model.IsActive,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow,
                    UpdatedBy = currentUsername
                };
                _context.InAppPopups.Add(entity);
            }

            await _context.SaveChangesAsync(ct);
            await _popupService.InvalidateCacheAsync(ct);
            BackgroundJob.Enqueue<IPopupBannerCacheService>(s => s.SyncDailyBannerCacheAsync());

            TempData["SuccessMessage"] = model.Id.HasValue && model.Id.Value > 0
                ? $"Đã cập nhật Popup \"{entity.Title}\" (v{entity.Version}) và làm mới Redis Cache."
                : $"Đã tạo mới chiến dịch Popup \"{entity.Title}\".";
            TempData["PreviewPopupId"] = entity.Id.ToString();

            return RedirectToAction(nameof(Index));
        }

        [HttpPost("ToggleActive/{id:long}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleActive(long id, CancellationToken ct = default)
        {
            var popup = await _context.InAppPopups.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (popup == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy Popup." });
            }

            popup.IsActive = !popup.IsActive;
            popup.UpdatedAt = DateTime.UtcNow;
            popup.UpdatedBy = User.Identity?.Name ?? "Admin";

            await _context.SaveChangesAsync(ct);
            await _popupService.InvalidateCacheAsync(ct);
            BackgroundJob.Enqueue<IPopupBannerCacheService>(s => s.SyncDailyBannerCacheAsync());

            return Json(new
            {
                success = true,
                message = popup.IsActive ? "Đã bật hiển thị Popup." : "Đã tắt hiển thị Popup.",
                data = new { id = popup.Id, isActive = popup.IsActive }
            });
        }

        [HttpPost("BumpVersion/{id:long}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BumpVersion(long id, CancellationToken ct = default)
        {
            var popup = await _context.InAppPopups.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (popup == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy Popup." });
            }

            popup.Version += 1;
            popup.UpdatedAt = DateTime.UtcNow;
            popup.UpdatedBy = User.Identity?.Name ?? "Admin";

            await _context.SaveChangesAsync(ct);
            await _popupService.InvalidateCacheAsync(ct);

            return Json(new
            {
                success = true,
                message = $"Đã tăng Version lên v{popup.Version} để hiển thị lại cho tất cả người dùng.",
                data = new { id = popup.Id, version = popup.Version }
            });
        }

        [HttpPost("Delete/{id:long}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(long id, CancellationToken ct = default)
        {
            var popup = await _context.InAppPopups.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (popup == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy Popup." });
            }

            _context.InAppPopups.Remove(popup);
            await _context.SaveChangesAsync(ct);
            await _popupService.InvalidateCacheAsync(ct);
            BackgroundJob.Enqueue<IPopupBannerCacheService>(s => s.SyncDailyBannerCacheAsync());

            return Json(new { success = true, message = $"Đã xóa Popup \"{popup.Title}\"." });
        }

        [HttpPost("UploadBackground")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UploadBackground([FromForm] List<IFormFile> files, long? popupId = null, CancellationToken ct = default)
        {
            if (files == null || files.Count == 0)
            {
                return BadRequest(new { success = false, message = "Vui lòng chọn ít nhất 1 tệp ảnh nền." });
            }

            var uploadedItems = new List<object>();
            var errors = new List<string>();

            foreach (var file in files)
            {
                var (ok, media, errorMsg) = await UploadSingleBannerImageAsync(file, popupId, ct);
                if (ok && media != null)
                {
                    uploadedItems.Add(new
                    {
                        id = media.Id,
                        originalFileName = media.OriginalFileName,
                        fileSize = media.FileSize,
                        syncStatus = media.SyncStatus,
                        proxyUrl = $"/media/{media.Id}"
                    });
                }
                else
                {
                    errors.Add($"{file.FileName}: {errorMsg}");
                }
            }

            if (uploadedItems.Count == 0)
            {
                return BadRequest(new
                {
                    success = false,
                    message = errors.Count > 0 ? string.Join(" | ", errors) : "Không tải lên được tệp ảnh nào."
                });
            }

            return Json(new
            {
                success = true,
                message = errors.Count == 0
                    ? $"Đã tải lên {uploadedItems.Count} ảnh nền thành công."
                    : $"Đã tải {uploadedItems.Count} ảnh. Lỗi {errors.Count} ảnh: {string.Join("; ", errors)}",
                data = uploadedItems
            });
        }

        [HttpPost("SaveSchedule")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveSchedule(
            [FromForm] PopupScheduleUpsertDto model,
            IFormFile? imageFile,
            CancellationToken ct = default)
        {
            if (model == null || model.PopupId <= 0)
            {
                return BadRequest(new { success = false, message = "Thiếu mã chiến dịch Popup." });
            }

            var popup = await _context.InAppPopups.FirstOrDefaultAsync(p => p.Id == model.PopupId, ct);
            if (popup == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy Popup mục tiêu." });
            }

            long resolvedCloudFileId = model.CloudFileId ?? 0;
            if (imageFile != null && imageFile.Length > 0)
            {
                var (ok, media, errorMsg) = await UploadSingleBannerImageAsync(imageFile, popup.Id, ct);
                if (!ok || media == null)
                {
                    return BadRequest(new { success = false, message = errorMsg ?? "Upload ảnh nền thất bại." });
                }

                resolvedCloudFileId = media.Id;
            }

            if (resolvedCloudFileId <= 0)
            {
                return BadRequest(new { success = false, message = "Vui lòng chọn ảnh từ thư viện hoặc tải ảnh mới lên." });
            }

            bool mediaExists = await _context.CloudMediaFiles
                .AsNoTracking()
                .AnyAsync(f => f.Id == resolvedCloudFileId && f.Category == CloudMediaCategory.BannerBg, ct);

            if (!mediaExists)
            {
                return BadRequest(new { success = false, message = "Ảnh nền được chọn không tồn tại trong nhóm BANNER_BG." });
            }

            var scheduleType = string.Equals(model.ScheduleType?.Trim(), PopupScheduleType.Weekly, StringComparison.OrdinalIgnoreCase)
                ? PopupScheduleType.Weekly
                : PopupScheduleType.Seasonal;

            if (model.IsoWeekNumber.HasValue && (model.IsoWeekNumber.Value < 1 || model.IsoWeekNumber.Value > 53))
            {
                return BadRequest(new { success = false, message = "Số tuần ISO phải nằm trong khoảng từ 1 đến 53." });
            }

            if (model.StartDate.HasValue && model.EndDate.HasValue && model.StartDate.Value.Date > model.EndDate.Value.Date)
            {
                return BadRequest(new { success = false, message = "Ngày bắt đầu lịch ảnh không được lớn hơn ngày kết thúc." });
            }

            DateTime? startDateUtc = model.StartDate.HasValue
                ? VietnamTimeHelper.NormalizeBusinessDateUtcKind(model.StartDate.Value)
                : null;
            DateTime? endDateUtc = model.EndDate.HasValue
                ? VietnamTimeHelper.NormalizeBusinessDateUtcKind(model.EndDate.Value)
                : null;

            InAppPopupBackgroundSchedule schedule;
            if (model.Id.HasValue && model.Id.Value > 0)
            {
                var existing = await _context.InAppPopupBackgroundSchedules
                    .FirstOrDefaultAsync(s => s.Id == model.Id.Value && s.PopupId == popup.Id, ct);

                if (existing == null)
                {
                    return NotFound(new { success = false, message = "Không tìm thấy lịch ảnh nền cần sửa." });
                }

                existing.ScheduleType = scheduleType;
                existing.Label = string.IsNullOrWhiteSpace(model.Label) ? null : model.Label.Trim();
                existing.CloudFileId = resolvedCloudFileId;
                existing.StartDate = startDateUtc;
                existing.EndDate = endDateUtc;
                existing.IsoWeekNumber = scheduleType == PopupScheduleType.Weekly ? model.IsoWeekNumber : null;
                existing.SortOrder = model.SortOrder;
                schedule = existing;
            }
            else
            {
                schedule = new InAppPopupBackgroundSchedule
                {
                    PopupId = popup.Id,
                    ScheduleType = scheduleType,
                    Label = string.IsNullOrWhiteSpace(model.Label) ? null : model.Label.Trim(),
                    CloudFileId = resolvedCloudFileId,
                    StartDate = startDateUtc,
                    EndDate = endDateUtc,
                    IsoWeekNumber = scheduleType == PopupScheduleType.Weekly ? model.IsoWeekNumber : null,
                    SortOrder = model.SortOrder,
                    CreatedAt = DateTime.UtcNow
                };
                _context.InAppPopupBackgroundSchedules.Add(schedule);
            }

            popup.UpdatedAt = DateTime.UtcNow;
            popup.UpdatedBy = User.Identity?.Name ?? "Admin";

            await _context.SaveChangesAsync(ct);
            await _popupService.InvalidateCacheAsync(ct);
            BackgroundJob.Enqueue<IPopupBannerCacheService>(s => s.SyncDailyBannerCacheAsync());

            return Json(new
            {
                success = true,
                message = "Đã lưu lịch ảnh nền và làm mới bộ đệm Redis.",
                data = new
                {
                    id = schedule.Id,
                    popupId = schedule.PopupId,
                    scheduleType = schedule.ScheduleType,
                    label = schedule.Label,
                    cloudFileId = schedule.CloudFileId,
                    imageUrl = $"/media/{schedule.CloudFileId}",
                    startDate = schedule.StartDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    endDate = schedule.EndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    isoWeekNumber = schedule.IsoWeekNumber,
                    sortOrder = schedule.SortOrder
                }
            });
        }

        [HttpPost("DeleteSchedule/{scheduleId:long}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteSchedule(long scheduleId, CancellationToken ct = default)
        {
            var schedule = await _context.InAppPopupBackgroundSchedules
                .Include(s => s.Popup)
                .FirstOrDefaultAsync(s => s.Id == scheduleId, ct);

            if (schedule == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy lịch ảnh nền." });
            }

            schedule.Popup.UpdatedAt = DateTime.UtcNow;
            schedule.Popup.UpdatedBy = User.Identity?.Name ?? "Admin";

            _context.InAppPopupBackgroundSchedules.Remove(schedule);
            await _context.SaveChangesAsync(ct);
            await _popupService.InvalidateCacheAsync(ct);
            BackgroundJob.Enqueue<IPopupBannerCacheService>(s => s.SyncDailyBannerCacheAsync());

            return Json(new { success = true, message = "Đã xóa lịch ảnh nền." });
        }

        [HttpPost("SyncBannerCache")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SyncBannerCache([FromServices] IPopupBannerCacheService bannerCacheService)
        {
            var report = await bannerCacheService.SyncDailyBannerCacheAsync();
            return Json(new
            {
                success = true,
                message = $"Đồng bộ cache ảnh banner hoàn tất (Tải về: {report.DownloadedToLocalCount}, Đã xóa local: {report.DeletedLocalCount}, Đẩy Drive trước khi xóa: {report.UploadedBeforeDeleteCount}).",
                data = report
            });
        }

        [HttpPost("DeleteBanner/{id:long}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteBanner(
            long id,
            [FromServices] IPopupBannerCacheService bannerCacheService,
            CancellationToken ct = default)
        {
            var media = await _context.CloudMediaFiles
                .FirstOrDefaultAsync(f => f.Id == id && f.Category == CloudMediaCategory.BannerBg, ct);

            if (media == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy ảnh banner cần xóa." });
            }

            // Chặn xóa nếu ảnh đang được dùng làm ảnh mặc định hoặc trong lịch của bất kỳ Popup chưa xóa nào
            var defaultUsers = await _context.InAppPopups
                .AsNoTracking()
                .Where(p => p.DefaultBgCloudFileId == id)
                .Select(p => p.Title)
                .ToListAsync(ct);

            var scheduleUsers = await _context.InAppPopupBackgroundSchedules
                .AsNoTracking()
                .Where(s => s.CloudFileId == id)
                .Select(s => s.Popup.Title)
                .Distinct()
                .ToListAsync(ct);

            var referencingTitles = defaultUsers
                .Concat(scheduleUsers)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (referencingTitles.Count > 0)
            {
                return BadRequest(new
                {
                    success = false,
                    message = $"Không thể xóa ảnh #{id} vì đang được sử dụng bởi chiến dịch: {string.Join(", ", referencingTitles)}. Hãy gỡ ảnh khỏi chiến dịch trước."
                });
            }

            // 1. Xóa ngay toàn bộ bản sao ở local (popup_banner_cache và cloud_fallback)
            bool deletedLocal = bannerCacheService.DeleteLocalBannerFiles(media);

            // 2. Xóa mềm bản ghi DB và giữ nguyên ExternalFileId để Hangfire Job lúc 02:00 sáng xóa trên Google Drive
            bool scheduledDriveDelete = !string.IsNullOrWhiteSpace(media.ExternalFileId);
            media.LocalFallbackPath = null;
            media.UpdatedAt = DateTime.UtcNow;
            _context.CloudMediaFiles.Remove(media); // Global ISoftDelete -> IsDeleted = true
            await _context.SaveChangesAsync(ct);

            return Json(new
            {
                success = true,
                message = scheduledDriveDelete
                    ? $"Đã xóa ảnh #{id} khỏi thư viện và local. Bản sao trên Google Drive sẽ được xóa tự động lúc 02:00 sáng."
                    : $"Đã xóa hoàn toàn ảnh #{id} khỏi thư viện và local.",
                data = new
                {
                    id,
                    deletedLocal,
                    scheduledDriveDelete
                }
            });
        }

        [HttpGet("Preview/{id:long}")]
        public async Task<IActionResult> Preview(long id, [FromQuery] DateTime? date = null, CancellationToken ct = default)
        {
            var popup = await _context.InAppPopups
                .AsNoTracking()
                .Include(p => p.BackgroundSchedules)
                .FirstOrDefaultAsync(p => p.Id == id, ct);

            if (popup == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy Popup." });
            }

            var targetVnDate = date.HasValue
                ? DateTime.SpecifyKind(date.Value.Date, DateTimeKind.Unspecified)
                : VietnamTimeHelper.Now;

            var resolved = _popupService.ResolveBackground(MapToCachedDto(popup), targetVnDate);
            return Json(new
            {
                success = true,
                message = "Xem trước ảnh nền thành công",
                data = new
                {
                    date = targetVnDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    isoWeek = ISOWeek.GetWeekOfYear(targetVnDate),
                    cloudFileId = resolved.CloudFileId,
                    backgroundUrl = resolved.BackgroundUrl,
                    badgeLabel = resolved.BadgeLabel,
                    matchedRuleType = resolved.MatchedRuleType
                }
            });
        }

        private async Task<(bool Success, CloudMediaFile? Media, string? ErrorMessage)> UploadSingleBannerImageAsync(
            IFormFile file,
            long? popupId,
            CancellationToken ct)
        {
            if (file.Length <= 0)
            {
                return (false, null, "Tệp ảnh trống.");
            }

            if (file.Length > MaxImageUploadBytes)
            {
                return (false, null, "Dung lượng mỗi ảnh không được vượt quá 10 MB.");
            }

            var ext = Path.GetExtension(file.FileName);
            if (!_imageOptimizer.IsSupportedImageExtension(ext))
            {
                return (false, null, "Chỉ hỗ trợ định dạng ảnh JPG, PNG, WebP hoặc GIF.");
            }

            try
            {
                await using var rawStream = file.OpenReadStream();
                var optimized = await _imageOptimizer.OptimizeToWebpAsync(
                    rawStream,
                    maxWidth: 1600,
                    maxHeight: 1600,
                    quality: 82,
                    ct: ct);

                await using var optimizedStream = optimized.OptimizedStream;
                long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);

                var webpFileName = $"{Path.GetFileNameWithoutExtension(file.FileName)}{optimized.FileExtension}";
                var media = await _storageService.UploadAsync(new CloudUploadRequest
                {
                    Content = optimizedStream,
                    OriginalFileName = webpFileName,
                    ContentType = optimized.ContentType,
                    Category = CloudMediaCategory.BannerBg,
                    EntityName = nameof(InAppPopup),
                    EntityId = popupId is > 0 ? popupId : null,
                    FolderSegments = new[] { "BannerPopups" },
                    UploadedBy = User.Identity?.Name ?? "Admin",
                    UploadedByUserId = userId > 0 ? userId : null,
                    AllowLocalFallback = true
                }, ct);

                return (true, media, null);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Upload ảnh banner popup thất bại cho tệp {FileName}", file.FileName);
                return (false, null, ex.Message);
            }
        }

        private static CachedPopupItemDto MapToCachedDto(InAppPopup p)
        {
            return new CachedPopupItemDto
            {
                Id = p.Id,
                Title = p.Title,
                ContentHtml = p.ContentHtml,
                CtaText = p.CtaText,
                CtaUrl = p.CtaUrl,
                TargetAudience = p.TargetAudience,
                DismissPolicy = p.DismissPolicy,
                BgScheduleMode = p.BgScheduleMode,
                PriorityLevel = PopupPriorityLevel.Normalize(p.PriorityLevel),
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
                    }).ToList()
            };
        }

        private static string? SanitizePopupHtml(string? html)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return null;
            }

            var cleaned = ScriptTagRegex.Replace(html, string.Empty);
            cleaned = InlineEventHandlerRegex.Replace(cleaned, string.Empty);
            cleaned = cleaned.Trim();
            return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
        }

        private static string NormalizeAudience(string? val)
        {
            var normalized = (val ?? string.Empty).Trim().ToUpperInvariant();
            return normalized switch
            {
                PopupTargetAudience.InternalOnly => PopupTargetAudience.InternalOnly,
                PopupTargetAudience.PublicTraCuu => PopupTargetAudience.PublicTraCuu,
                _ => PopupTargetAudience.All
            };
        }

        private static string NormalizeDismissPolicy(string? val)
        {
            var normalized = (val ?? string.Empty).Trim().ToUpperInvariant();
            return normalized switch
            {
                PopupDismissPolicy.OncePerWeek => PopupDismissPolicy.OncePerWeek,
                PopupDismissPolicy.OncePerCampaign => PopupDismissPolicy.OncePerCampaign,
                _ => PopupDismissPolicy.OncePerDay
            };
        }

        private static string NormalizeBgMode(string? val)
        {
            var normalized = (val ?? string.Empty).Trim().ToUpperInvariant();
            return normalized switch
            {
                PopupBgScheduleMode.Seasonal => PopupBgScheduleMode.Seasonal,
                PopupBgScheduleMode.Weekly => PopupBgScheduleMode.Weekly,
                PopupBgScheduleMode.RotateWeekly => PopupBgScheduleMode.RotateWeekly,
                PopupBgScheduleMode.DefaultOnly => PopupBgScheduleMode.DefaultOnly,
                _ => PopupBgScheduleMode.Auto
            };
        }
    }
}
