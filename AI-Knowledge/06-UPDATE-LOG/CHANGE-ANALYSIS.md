# BÁO CÁO PHÂN TÍCH THAY ĐỔI MÃ NGUỒN (CHANGE ANALYSIS REPORT)

- **Dự án:** `ManagerStudentCaltholic`
- **Thời gian phân tích:** `2026-12-19T09:22:00+07:00`
- **Vai trò:** Senior Software Architect & Codebase Analyst
- **Baseline đối chiếu từ `AI-Knowledge/06-UPDATE-LOG/KNOWLEDGE-BASELINE.json`:**
  - `lastFeatureSync`: `Fix-Sec-Inf (PR #99) + OAuth2 Drive (37a30f3)` (`lastFeatureSyncCommit = 37a30f3`, ghi nhận đồng bộ tại commit `6e2b975` ngày `2026-11-25`)
  - `lastIndexedCommit`: `2a3263d` *(khoảng chênh chỉ mục `03-CODE-INDEX/` từ `2a3263d..37a30f3` vẫn đang theo dõi trong `PENDING-UPDATES.md`)*
- **Commit mục tiêu (`HEAD` trên nhánh `main`):** `00c6049` (`fix button close inapp banner`), bao gồm chuỗi thay đổi từ `6e2b975..00c6049`:
  - `PR #100` & `PR #101` (`36ea520`, `07c017d` — `desktop_taskbar_layout`): Tái thiết kế Sidebar Desktop (`_Layout.cshtml`, `desktop-sidebar.css`).
  - `PR #102` & `PR #103` (`80c1961`, `facf4ed` — `FEAT-P6-02`): Cột điểm Chuyên cần theo học kỳ, xem xét/chạy thử Redis Dry-run và chốt điểm vào Sổ điểm.
  - `PR #104` (`b8738f1` — `hotfix_critical_bug`): Bổ sung `/Home/Privacy` (`Views/Home/Privacy.cshtml`) và hotfix.
  - `2399cfe` (`Upgrade Dashboard Admin`): Nâng cấp `LogsController`, `RestoredDriveLogService`, `SystemMetricsCollector`, `LogRetentionBackgroundService`, `Dockerfile`.
  - `PR #105` (`d2bd79f` — `FEAT-EVT-POPUP`) & các commit tinh chỉnh `631adaf` ➔ `00c6049`: Hệ thống In-App Popup Banner sự kiện & Lịch ảnh nền theo Mùa/Tuần, bộ đệm ảnh local `PopupBannerCacheService`, `CloudMediaController` route công khai `/media/{id:long}`, `README.md`.
- **Phạm vi diff chính (`6e2b975..00c6049`):** **66 tệp** trong git diff, gồm **59 tệp** mã nguồn/test/SQL/UI/README (`31 Added`, `28 Modified`, `0 Deleted`, `0 Renamed`) và **7 tệp** trong `AI-Knowledge/` đã được cập nhật cục bộ ở các commit trung gian (`3079269`, `bfe6bd2`, `2399cfe`).

---

## 1. Phân loại các File Thay đổi (`6e2b975..00c6049`, ngoài `AI-Knowledge/`)

### 1.1. Added (`31` tệp mới tạo)

| STT | Đường dẫn | Tầng (Layer) | Số dòng (+/-) | Nhóm Feature |
|---|---|---|---|---|
| 1 | `ManagerStudentCaltholic/Controllers/PopupAdminController.cs` | Controller | +788 / -0 | `FEAT-EVT-POPUP` |
| 2 | `ManagerStudentCaltholic/Interface/Services/IAttendanceScoreReviewService.cs` | Interface | +64 / -0 | `FEAT-P6-02` |
| 3 | `ManagerStudentCaltholic/Interface/Services/IInAppPopupService.cs` | Interface | +23 / -0 | `FEAT-EVT-POPUP` |
| 4 | `ManagerStudentCaltholic/Interface/Services/IPopupBannerCacheService.cs` | Interface | +34 / -0 | `FEAT-EVT-POPUP` |
| 5 | `ManagerStudentCaltholic/Interface/Services/IRedisAttendanceReviewService.cs` | Interface | +51 / -0 | `FEAT-P6-02` |
| 6 | `ManagerStudentCaltholic/Interface/Services/IRestoredDriveLogService.cs` | Interface | +27 / -0 | `FEAT-P5-08` (Admin Logs) |
| 7 | `ManagerStudentCaltholic/Models/DTOs/AttendanceScoreReviewDtos.cs` | Model / DTO | +432 / -0 | `FEAT-P6-02` |
| 8 | `ManagerStudentCaltholic/Models/DTOs/InAppPopupDtos.cs` | Model / DTO | +100 / -0 | `FEAT-EVT-POPUP` |
| 9 | `ManagerStudentCaltholic/Models/Entities/AttendanceGradingConfig.cs` | Entity | +43 / -0 | `FEAT-P6-02` |
| 10 | `ManagerStudentCaltholic/Models/Entities/GradeAuditLog.cs` | Entity | +58 / -0 | `FEAT-P6-02` |
| 11 | `ManagerStudentCaltholic/Models/Entities/InAppPopup.cs` | Entity | +170 / -0 | `FEAT-EVT-POPUP` |
| 12 | `ManagerStudentCaltholic/Models/ViewModels/PopupManagerViewModel.cs` | ViewModel | +50 / -0 | `FEAT-EVT-POPUP` |
| 13 | `ManagerStudentCaltholic/Services/AttendanceHybridFormulaEngine.cs` | Service / Engine | +277 / -0 | `FEAT-P6-02` |
| 14 | `ManagerStudentCaltholic/Services/AttendanceScoreReviewService.cs` | Service | +1554 / -0 | `FEAT-P6-02` |
| 15 | `ManagerStudentCaltholic/Services/InAppPopupService.cs` | Service | +304 / -0 | `FEAT-EVT-POPUP` |
| 16 | `ManagerStudentCaltholic/Services/PopupBannerCacheService.cs` | Service | +686 / -0 | `FEAT-EVT-POPUP` |
| 17 | `ManagerStudentCaltholic/Services/RedisAttendanceReviewService.cs` | Service / Cache | +444 / -0 | `FEAT-P6-02` |
| 18 | `ManagerStudentCaltholic/Services/RestoredDriveLogService.cs` | Service + BackgroundService | +621 / -0 | `FEAT-P5-08` (Admin Logs) |
| 19 | `ManagerStudentCaltholic/Views/Admin/PopupManager.cshtml` | Razor View | +1359 / -0 | `FEAT-EVT-POPUP` |
| 20 | `ManagerStudentCaltholic/Views/Grades/AttendanceScoreReview.cshtml` | Razor View | +534 / -0 | `FEAT-P6-02` |
| 21 | `ManagerStudentCaltholic/Views/Home/Privacy.cshtml` | Razor View | +59 / -0 | `Core / Home` |
| 22 | `ManagerStudentCaltholic/Views/Shared/_InAppPopupModal.cshtml` | Razor Partial View | +155 / -0 | `FEAT-EVT-POPUP` |
| 23 | `ManagerStudentCaltholic/wwwroot/css/desktop-sidebar.css` | Static CSS | +589 / -0 | `Desktop UI` |
| 24 | `ManagerStudentCaltholic/wwwroot/js/attendance-score-review.js` | Static JS | +1108 / -0 | `FEAT-P6-02` |
| 25 | `ManagerStudentCaltholic/wwwroot/js/popup-banner.js` | Static JS | +293 / -0 | `FEAT-EVT-POPUP` |
| 26 | `script/20261208_GradeConfigurations_AttendanceScoreColumn_Semester.sql` | SQL Script (pgAdmin) | +409 / -0 | `FEAT-P6-02` |
| 27 | `script/20261218_InAppPopups_BackgroundSchedules_FeatEvtPopup.sql` | SQL Script (pgAdmin) | +118 / -0 | `FEAT-EVT-POPUP` |
| 28 | `script/20261219_InAppPopups_ContentHtml_Nullable.sql` | SQL Script (pgAdmin) | +17 / -0 | `FEAT-EVT-POPUP` |
| 29 | `script/20261219_InAppPopups_PriorityLevel.sql` | SQL Script (pgAdmin) | +34 / -0 | `FEAT-EVT-POPUP` |
| 30 | `tests/ManagerStudentCaltholic.Tests/AttendanceScoreReviewTests.cs` | Unit Test | +468 / -0 | `FEAT-P6-02` |
| 31 | `tests/ManagerStudentCaltholic.Tests/GoogleDriveStorageServiceTests.cs` | Unit Test | +172 / -0 | `FEAT-P5-08` |

### 1.2. Modified (`28` tệp ngoài `AI-Knowledge/`)

| STT | Đường dẫn | Tầng (Layer) | Số dòng (+/-) |
|---|---|---|---|
| 1 | `ManagerStudentCaltholic/Controllers/CloudMediaController.cs` | Controller | +45 / -13 |
| 2 | `ManagerStudentCaltholic/Controllers/GradesController.cs` | Controller | +254 / -6 |
| 3 | `ManagerStudentCaltholic/Controllers/HomeController.cs` | Controller | +15 / -1 |
| 4 | `ManagerStudentCaltholic/Controllers/LogsController.cs` | Controller | +154 / -12 |
| 5 | `ManagerStudentCaltholic/Data/ParishDbContext.cs` | Data / EF Core | +133 / -0 |
| 6 | `ManagerStudentCaltholic/Dockerfile` | Deployment / Docker | +1 / -0 |
| 7 | `ManagerStudentCaltholic/Extensions/ServiceCollectionExtensions.cs` | Extension / DI | +11 / -0 |
| 8 | `ManagerStudentCaltholic/Interface/Services/ICacheService.cs` | Interface | +4 / -0 |
| 9 | `ManagerStudentCaltholic/Interface/Services/IGoogleDriveStorageService.cs` | Interface | +3 / -0 |
| 10 | `ManagerStudentCaltholic/Interface/Services/IGradeCalculationService.cs` | Interface | +11 / -0 |
| 11 | `ManagerStudentCaltholic/Models/DTOs/CloudMediaDtos.cs` | Model / DTO | +24 / -0 |
| 12 | `ManagerStudentCaltholic/Models/Entities/CloudMediaFile.cs` | Entity | +1 / -0 |
| 13 | `ManagerStudentCaltholic/Models/Entities/GradeConfiguration.cs` | Entity | +2 / -0 |
| 14 | `ManagerStudentCaltholic/Models/ViewModels/GradeViewModels.cs` | ViewModel | +5 / -0 |
| 15 | `ManagerStudentCaltholic/Models/ViewModels/LogEntryViewModel.cs` | ViewModel / DTO | +32 / -2 |
| 16 | `ManagerStudentCaltholic/Program.cs` | Entrypoint / Hangfire | +15 / -0 |
| 17 | `ManagerStudentCaltholic/Services/FeatureNavigationService.cs` | Service | +30 / -12 |
| 18 | `ManagerStudentCaltholic/Services/GoogleDriveStorageService.cs` | Service / Storage | +317 / -8 |
| 19 | `ManagerStudentCaltholic/Services/GradeCalculationService.cs` | Service | +36 / -0 |
| 20 | `ManagerStudentCaltholic/Services/LogRetentionBackgroundService.cs` | Service / Background | +8 / -0 |
| 21 | `ManagerStudentCaltholic/Services/RedisCacheService.cs` | Service / Cache | +5 / -0 |
| 22 | `ManagerStudentCaltholic/Services/SystemMetricsCollector.cs` | Service / Telemetry | +63 / -0 |
| 23 | `ManagerStudentCaltholic/Views/Grades/Index.cshtml` | Razor View | +114 / -32 |
| 24 | `ManagerStudentCaltholic/Views/Logs/Index.cshtml` | Razor View | +529 / -55 |
| 25 | `ManagerStudentCaltholic/Views/Shared/_Layout.cshtml` | Razor Layout | +444 / -322 |
| 26 | `ManagerStudentCaltholic/Views/Shared/_LayoutMobileHeader.cshtml` | Razor Partial View | +16 / -0 |
| 27 | `ManagerStudentCaltholic/wwwroot/css/site.css` | Static CSS | +274 / -14 |
| 28 | `README.md` | Repo Documentation | +53 / -0 |

### 1.3. Deleted & Renamed
- **Deleted:** `0` tệp.
- **Renamed:** `0` tệp.

### 1.4. Các tệp `AI-Knowledge/` đã thay đổi cục bộ trong khoảng `6e2b975..00c6049`
- **Added (`1`):** `AI-Knowledge/05-FEATURES/FEAT-P6-02-ATTENDANCE-SCORE-COLUMN-AND-REVIEW.md` (commit `3079269`).
- **Modified (`6`):** `AI-Knowledge/02-DATABASE/DATABASE-OVERVIEW.md`, `AI-Knowledge/02-DATABASE/TABLE-INDEX.json`, `AI-Knowledge/05-FEATURES/FEAT-P5-08-GOOGLE-DRIVE-STORAGE-AND-LOG-BACKJOB.md`, `AI-Knowledge/06-UPDATE-LOG/PENDING-UPDATES.md`, `AI-Knowledge/06-UPDATE-LOG/UPDATE-LOG.md`, `AI-Knowledge/AI-KNOWLEDGE-STRUCTURE.md`.

---

## 2. Phân tích Chi tiết Thay đổi Theo Nhóm

### 2.1. Phân hệ Cột điểm Chuyên cần & Xem xét/Chốt điểm (`FEAT-P6-02`)
- **Entities & Schema:**
  - Thêm `AttendanceGradingConfig` (`AttendanceGradingConfigs`), `GradeAuditLog` (`AttendanceScoreAuditLogs`), và hằng `GradeConfiguration.ScoreTypeAttendance = "ATTENDANCE"`.
  - `ParishDbContext`: Thêm 2 `DbSet`, cấu hình `HasQueryFilter`, khóa ngoại, index và `jsonb` columns; SQL script `script/20261208_GradeConfigurations_AttendanceScoreColumn_Semester.sql` tạo bảng và unique partial index `UX_GradeConfigurations_Attendance_PerClass`, `UX_GradeConfigurations_Attendance_Global`.
- **Services & Interfaces:**
  - `AttendanceHybridFormulaEngine` (`static class`): Tính toán công thức kết hợp (Best-match / First-match, đánh giá riêng `SundayMassLinedUp` và `Present`).
  - `IRedisAttendanceReviewService` / `RedisAttendanceReviewService`: Lưu bản nháp/dry-run trên Redis (TTL 12h) có fallback `ConcurrentDictionary` nội bộ.
  - `IAttendanceScoreReviewService` / `AttendanceScoreReviewService`: Luồng nghiệp vụ 5 bước (kiểm tra quyền `CanAccessPageAsync`, `CanAccessClassAsync`, cấu hình công thức, dry-run, chốt điểm ghi `GradeRecord` + `GradeAuditLog`).
  - `IGradeCalculationService` / `GradeCalculationService`: Thêm overload `CalculateSemesterAverage(scores, configs, bool requireAttendanceColumn)` và `HasAttendanceScorePresent(...)`.
- **Controller, Routes & UI:**
  - `GradesController`: Inject `IAttendanceScoreReviewService`; `Index` truyền `requireAttendanceColumn: true` và cập nhật `CanAccessAttendanceScoreReview`, `HasAttendanceColumnInCurrentSemester`; bổ sung 9 actions mới (`AttendanceScoreReview`, `GetAttendanceReviewInit`, `EnsureAttendanceScoreColumn`, `SaveAttendanceGradingConfig`, `GetAttendanceReviewStudents`, `SaveAttendanceReviewItemToRedis`, `BatchDryRunAttendanceScoresToRedis`, `RemoveAttendanceReviewItemFromRedis`, `EndAttendanceDryRun`, `SaveAttendanceScoresToGradebook`).
  - `FeatureNavigationService`: Thêm `ACD_ATTENDANCE_SCORE_REVIEW` (`/Grades/AttendanceScoreReview`).
  - `Views/Grades/AttendanceScoreReview.cshtml`, `Views/Grades/Index.cshtml`, `wwwroot/js/attendance-score-review.js`, `_Layout.cshtml`, `_LayoutMobileHeader.cshtml`.

### 2.2. Hệ thống In-App Popup Banner & Lịch Ảnh Nền Mùa/Tuần (`FEAT-EVT-POPUP`)
- **Entities & Schema:**
  - Thêm `InAppPopup` (`ISoftDelete`, hỗ trợ `PriorityLevel`: `CRITICAL`/`HIGH`/`MEDIUM`/`LOW`, `TargetAudience`, `DismissPolicy`, `BgScheduleMode`, `ContentHtml` nullable) và `InAppPopupBackgroundSchedule` (`SEASONAL`/`WEEKLY`).
  - Thêm `CloudMediaCategory.BannerBg = "BANNER_BG"` trong `CloudMediaFile.cs`.
  - 3 SQL scripts: `20261218_InAppPopups_BackgroundSchedules_FeatEvtPopup.sql`, `20261219_InAppPopups_ContentHtml_Nullable.sql`, `20261219_InAppPopups_PriorityLevel.sql`.
- **Services, Cache & Hangfire Jobs:**
  - `IInAppPopupService` / `InAppPopupService`: Đánh giá danh sách popup đang hiệu lực theo thời gian UTC+7, đối tượng (`INTERNAL_ONLY` / `PUBLIC_TRACUU` / `ALL`), sắp xếp theo `PriorityLevel`, chọn ảnh nền theo lịch Mùa/Tuần; cache metadata trên Redis qua `CacheKeys.ActivePopupConfig = "system:active_popup_config"` và `ICacheService.InvalidateActivePopupCacheAsync`.
  - `IPopupBannerCacheService` / `PopupBannerCacheService`: Lưu đệm file ảnh banner trên ổ đĩa cục bộ (`PrivateUploads/popup_banner_cache`), không lưu binary trên Redis; cung cấp `TryOpenLocalBanner`, `SyncDailyBannerCacheAsync`, `PurgeDeletedBannersFromDriveAsync`.
  - `IGoogleDriveStorageService` / `GoogleDriveStorageService`: Thêm `CheckFileExistsOnDriveAsync`, `EnsureLocalFileSyncedToDriveAsync`, `DeleteFileOnDriveOnlyAsync`, và enum `DriveFileCheckStatus`.
  - `Program.cs`: Đăng ký 2 Hangfire RecurringJob mới (`sync-daily-popup-banner-cache` lúc `00:00` UTC+7, `purge-deleted-popup-banners-drive` lúc `02:00` UTC+7).
- **Controllers, Routes & UI:**
  - `PopupAdminController` (`[Route("Admin/Popups")]`, `[Authorize(Roles = "Admin,ExecutiveBoard")]`): `Index`, `Save`, `ToggleActive/{id}`, `BumpVersion/{id}`, `Delete/{id}`, `UploadBackground`, `SaveSchedule`, `DeleteSchedule/{scheduleId}`, `SyncBannerCache`, `DeleteBanner/{id}`, `Preview/{id}`.
  - `HomeController`: Thêm `GET /Home/ActivePopup` (`[AllowAnonymous]`) và `GET /Home/Privacy` (`[AllowAnonymous]`).
  - `CloudMediaController`: Thêm `[AllowAnonymous]` và route phụ `[HttpGet("media/{id:long}")]`; mở quyền ẩn danh cho `BANNER_BG`, ưu tiên đọc local từ `IPopupBannerCacheService.TryOpenLocalBanner` trước khi gọi `IGoogleDriveStorageService.DownloadAsync`.
  - Views/Static: `Views/Admin/PopupManager.cshtml`, `Views/Shared/_InAppPopupModal.cshtml`, `wwwroot/js/popup-banner.js`, `wwwroot/css/site.css`, `_Layout.cshtml`, `_LayoutMobileHeader.cshtml`.

### 2.3. Nâng cấp Admin Logs, Google Drive Restore & System Metrics (`FEAT-P5-08` mở rộng)
- `IRestoredDriveLogService` / `RestoredDriveLogService` + `RestoredLogCleanupBackgroundService` (HostedService): Giải nén log tải từ Google Drive vào `/app/PrivateUploads/restored_logs` với TTL 10 phút và dọn tự động; bổ sung lưới an toàn dọn `restored_logs` trong `LogRetentionBackgroundService` và tạo thư mục trong `Dockerfile`.
- `LogsController`: Thêm `POST /Admin/Logs/RestoreDriveLog`, `POST /Admin/Logs/DeleteRestoredLog`; cập nhật `Index` hỗ trợ `source=restored`; `HealthStats` bổ sung chi tiết RAM (`GcHeapMemoryMb`, `TotalAvailableMemoryMb`), đĩa (`IsDiskInfoAvailable`, `DiskTotalGb`, `DiskUsedGb`, `DiskFreeGb`) từ `SystemMetricsCollector` và thống kê `RestoredTempLogsCount`/`SizeMb`.
- `GoogleDriveStorageServiceTests`: Thêm 5 unit test kiểm tra `IsNonRetryableDriveException` và `GetHealthStatusAsync` (ServiceAccount vs OAuth2).

### 2.4. Tái thiết kế Sidebar Desktop & Trang Privacy (`Desktop UI` & `Core`)
- `_Layout.cshtml` + `wwwroot/css/desktop-sidebar.css`: Chuyển đổi thanh điều hướng Desktop sang dạng sidebar thu gọn/mở rộng có lưu trạng thái `localStorage` (`sidebar_collapsed`, `desktop_sidebar_groups_v1`), gắn liên kết `PopupAdmin` và `AttendanceScoreReview`, nhúng `_InAppPopupModal` và `popup-banner.js`.
- `Views/Home/Privacy.cshtml` + `HomeController.Privacy()`.
