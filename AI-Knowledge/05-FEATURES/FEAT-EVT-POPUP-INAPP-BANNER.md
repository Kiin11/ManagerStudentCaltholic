# FEATURE SPECIFICATION: IN-APP POPUP BANNER SỰ KIỆN & LỊCH ẢNH NỀN MÙA/TUẦN (`FEAT-EVT-POPUP`)

> **Trạng thái:** `COMPLETED` (`PR #105` + các commit tinh chỉnh `631adaf` ➔ `00c6049`)  
> **Module:** `PopupAdmin` / `Home` / `CloudMedia` / `Cache` (`parish_redis`)  
> **Mức độ truy cập:** Quản trị tại `/Admin/Popups/*` (`UserRole.Admin`, `UserRole.ExecutiveBoard`); Hiển thị công khai & nội bộ qua `GET /Home/ActivePopup` và `GET /media/{id:long}` / `/CloudMedia/File/{id:long}` (`[AllowAnonymous]` riêng `BANNER_BG`)  
> **Bảng Database Tác Động:** `InAppPopups`, `InAppPopupBackgroundSchedules`, `CloudMediaFiles` (`Category = "BANNER_BG"`)  
> **SQL Scripts pgAdmin:** `script/20261218_InAppPopups_BackgroundSchedules_FeatEvtPopup.sql`, `script/20261219_InAppPopups_ContentHtml_Nullable.sql`, `script/20261219_InAppPopups_PriorityLevel.sql`

---

## 1. Mục đích & Bối cảnh Nghiệp vụ

Cung cấp hệ thống thông báo sự kiện dạng **In-App Popup Banner** toàn cục trên ứng dụng web (cả nhánh nội bộ và cổng tra cứu `/TraCuu`) với các khả năng:
- Quản lý nhiều chiến dịch popup theo khoảng thời gian (`StartDate` - `EndDate`), đối tượng nhận (`ALL`, `INTERNAL_ONLY`, `PUBLIC_TRACUU`), chính sách ẩn (`ONCE_PER_DAY`, `ONCE_PER_WEEK`, `ONCE_PER_CAMPAIGN`), và **4 mức độ ưu tiên** (`CRITICAL`, `HIGH`, `MEDIUM`, `LOW`).
- Hỗ trợ **banner chỉ có ảnh** (`ContentHtml` nullable) hoặc kết hợp nội dung HTML + nút kêu gọi hành động (`CtaText`, `CtaUrl`).
- Tự động đổi ảnh nền theo **Lịch Mùa (`SEASONAL`)** hoặc **Lịch Tuần (`WEEKLY` / `ROTATE_WEEKLY`)** theo múi giờ Việt Nam (`UTC+7`).
- **Bộ đệm ảnh Local-First (`PopupBannerCacheService`):** Lưu file ảnh banner trên đĩa cục bộ (`PrivateUploads/popup_banner_cache`) để phục vụ nhanh, tuyệt đối **không lưu binary ảnh trên Redis** (chỉ cache metadata cấu hình trên Redis key `system:active_popup_config`).

---

## 2. Thành phần Source Code Tham gia

| Tầng | File Path | Symbol / Thành phần | Vai trò |
|---|---|---|---|
| **Entity** | `Models/Entities/InAppPopup.cs` | `InAppPopup`, `InAppPopupBackgroundSchedule`, `PopupTargetAudience`, `PopupDismissPolicy`, `PopupBgScheduleMode`, `PopupScheduleType`, `PopupPriorityLevel` | Thực thể chiến dịch popup (`ISoftDelete`) và lịch ảnh nền Mùa/Tuần |
| **Entity** | `Models/Entities/CloudMediaFile.cs` | `CloudMediaCategory.BannerBg` (`"BANNER_BG"`) | Phân loại tệp ảnh nền popup trên `CloudMediaFiles` |
| **Database** | `Data/ParishDbContext.cs` | `InAppPopups`, `InAppPopupBackgroundSchedules` | Ánh xạ EF Core, Global Query Filter `!e.IsDeleted`, index `PriorityLevel`, `(IsActive, StartDate, EndDate)` |
| **DTO / VM** | `Models/DTOs/InAppPopupDtos.cs`, `Models/DTOs/CloudMediaDtos.cs`, `Models/ViewModels/PopupManagerViewModel.cs` | `ActivePopupViewDto`, `CachedPopupConfigDto`, `PopupBannerSyncReportDto`, `PopupManagerViewModel` | DTO truyền tải cấu hình popup, báo cáo sync banner và ViewModel quản trị |
| **Interface** | `Interface/Services/IInAppPopupService.cs`, `IPopupBannerCacheService.cs`, `ICacheService.cs`, `IGoogleDriveStorageService.cs` | `IInAppPopupService`, `IPopupBannerCacheService`, `CacheKeys.ActivePopupConfig` | Hợp đồng truy xuất popup hiệu lực, bộ đệm ảnh local và đồng bộ/xóa ảnh trên Drive |
| **Service** | `Services/InAppPopupService.cs` | `InAppPopupService` | Lọc chiến dịch hiệu lực (UTC+7), sắp xếp theo `PriorityLevel`, chọn ảnh nền theo `BgScheduleMode` |
| **Service** | `Services/PopupBannerCacheService.cs` | `PopupBannerCacheService` | `TryOpenLocalBanner`, `SyncDailyBannerCacheAsync`, `PurgeDeletedBannersFromDriveAsync` |
| **Service** | `Services/RedisCacheService.cs`, `Services/GoogleDriveStorageService.cs` | `InvalidateActivePopupCacheAsync`, `CheckFileExistsOnDriveAsync`, `EnsureLocalFileSyncedToDriveAsync`, `DeleteFileOnDriveOnlyAsync` | Xóa cache `system:active_popup_config` và đồng bộ/dọn file ảnh trên Google Drive |
| **Infra / Job** | `Extensions/ServiceCollectionExtensions.cs`, `Program.cs` | `sync-daily-popup-banner-cache` (`0 0 * * *`), `purge-deleted-popup-banners-drive` (`0 2 * * *`) | Đăng ký DI và 2 Hangfire RecurringJob múi giờ `Asia/Ho_Chi_Minh` |
| **Controller** | `Controllers/PopupAdminController.cs` | `[Route("Admin/Popups")]` (`Index`, `Save`, `ToggleActive`, `BumpVersion`, `Delete`, `UploadBackground`, `SaveSchedule`, `DeleteSchedule`, `SyncBannerCache`, `DeleteBanner`, `Preview`) | Quản trị CRUD chiến dịch popup, upload ảnh nền, lịch Mùa/Tuần và xem trước |
| **Controller** | `Controllers/HomeController.cs`, `Controllers/CloudMediaController.cs` | `HomeController.ActivePopup`, `CloudMediaController.File` (`[HttpGet("media/{id:long}")]`) | API lấy hàng đợi popup hiệu lực và endpoint ẩn danh phục vụ ảnh `BANNER_BG` |
| **View / Static** | `Views/Admin/PopupManager.cshtml`, `Views/Shared/_InAppPopupModal.cshtml`, `Views/Shared/_Layout.cshtml`, `Views/Shared/_LayoutMobileHeader.cshtml`, `wwwroot/js/popup-banner.js`, `wwwroot/css/site.css` | Giao diện quản trị & Modal popup toàn cục | Trang quản trị, modal hiển thị hàng đợi popup và logic ẩn theo `localStorage` |

---

## 3. Luồng Xử lý Chính

1. **Tải trang (`_Layout.cshtml` ➔ `_InAppPopupModal.cshtml` ➔ `popup-banner.js`):**
   - Trình duyệt gọi `GET /Home/ActivePopup?isLookupPage=...`.
   - `InAppPopupService` lấy cấu hình từ Redis (`system:active_popup_config`) hoặc PostgreSQL, lọc các popup đang `IsActive` trong khung giờ UTC+7, lọc theo `TargetAudience`, sắp xếp theo `PopupPriorityLevel.GetSortRank` (`CRITICAL` ➔ `LOW`), và chọn `CloudFileId` ảnh nền theo lịch `SEASONAL` / `WEEKLY`.
   - Client JS kiểm tra `localStorage` theo `DismissPolicy` & `Version` rồi hiển thị hàng đợi popup qua `_InAppPopupModal`.
2. **Phục vụ ảnh nền (`CloudMediaController.File`):**
   - Ảnh `BANNER_BG` được phép truy cập `[AllowAnonymous]` qua `/media/{id:long}` hoặc `/CloudMedia/File/{id:long}`.
   - Hệ thống gọi `IPopupBannerCacheService.TryOpenLocalBanner(media)` đọc trực tiếp từ đĩa cục bộ (`Cache-Control: public, max-age=86400`, header `X-Banner-Source`); nếu chưa có trên đĩa mới fallback sang `IGoogleDriveStorageService.DownloadAsync`.
3. **Đồng bộ & Dọn dẹp định kỳ (Hangfire):**
   - `00:00` hàng ngày (`sync-daily-popup-banner-cache`): Tải ảnh banner của các chiến dịch đang hoạt động về đĩa cục bộ và dọn các ảnh cũ/hết hạn sau khi xác minh đã sao lưu trên Google Drive.
   - `02:00` hàng ngày (`purge-deleted-popup-banners-drive`): Xóa vĩnh viễn trên Google Drive các ảnh banner đã bị xóa mềm.
