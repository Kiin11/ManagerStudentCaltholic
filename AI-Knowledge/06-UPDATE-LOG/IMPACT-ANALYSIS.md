# BÁO CÁO PHÂN TÍCH TÁC ĐỘNG (IMPACT ANALYSIS REPORT)

- **Dự án:** `ManagerStudentCaltholic`
- **Thời gian phân tích:** `2026-12-19T09:22:00+07:00`
- **Phạm vi đối chiếu:** `6e2b975` (`37a30f3` baseline sync) ➔ `HEAD` (`00c6049`), kèm ghi chú khoảng nền `2a3263d..37a30f3` cho `03-CODE-INDEX/`.

---

## 1. Phân loại Mức độ Ảnh hưởng Tổng thể

### **Mức độ: HIGH (Ảnh hưởng nhiều feature, module, database schema, routes công khai và layout toàn cục)**

**Căn cứ kỹ thuật đã xác minh trong mã nguồn:**
1. **Thay đổi Database Schema & `ParishDbContext`:** Thêm 4 bảng mới (`AttendanceGradingConfigs`, `AttendanceScoreAuditLogs`, `InAppPopups`, `InAppPopupBackgroundSchedules`) và unique partial indexes trên `GradeConfigurations` qua `ParishDbContext.cs` và 4 SQL scripts (`script/20261208_*.sql`, `20261218_*.sql`, `20261219_*.sql`).
2. **Thay đổi hành vi nghiệp vụ Sổ điểm (`GradeCalculationService` & `GradesController`):** `GradesController.Index` chuyển sang gọi `CalculateSemesterAverage(..., requireAttendanceColumn: true)`, khiến lớp thiếu cột/điểm chuyên cần không tự tính ĐTB học kỳ hoặc gán trạng thái `"Chưa đủ cột (Thiếu Chuyên cần)"`. Bổ sung 9 endpoints `AttendanceScoreReview` và cấu hình Redis draft/dry-run.
3. **Mở rộng bề mặt Route công khai & Media Proxy (`CloudMediaController`, `HomeController`, `PopupAdminController`):**
   - `CloudMediaController.File` bổ sung `[AllowAnonymous]` và route `/media/{id:long}` để phục vụ ảnh `BANNER_BG` trực tiếp từ đĩa cục bộ qua `IPopupBannerCacheService.TryOpenLocalBanner` trước khi fallback sang Google Drive.
   - `HomeController` bổ sung `[AllowAnonymous] ActivePopup` và `Privacy`.
   - `PopupAdminController` bổ sung nhóm route `/Admin/Popups/*` cho `Admin` và `ExecutiveBoard`.
4. **Thay đổi Layout Toàn cục (`_Layout.cshtml`, `_LayoutMobileHeader.cshtml`, `desktop-sidebar.css`):** Tái cấu trúc hoàn toàn điều hướng Desktop (`#app-sidebar`) và nhúng `_InAppPopupModal` + `popup-banner.js` trên mọi trang dùng `_Layout.cshtml`.
5. **Thay đổi Background Jobs & Hạ tầng Lưu trữ:** Bổ sung 2 Hangfire RecurringJob (`00:00`, `02:00` UTC+7), 1 `BackgroundService` (`RestoredLogCleanupBackgroundService`), và thư mục `/app/PrivateUploads/restored_logs` trong `Dockerfile`.

---

## 2. Ma trận Phụ thuộc & Thành phần Bị Ảnh hưởng

Quy ước bằng chứng:
- **[Xác nhận được]**: Có lời gọi trực tiếp, kế thừa/DI, tham chiếu Razor/JS hoặc cấu hình EF Core đã kiểm chứng trực tiếp trong mã nguồn.
- **[Suy luận kiến trúc]**: Tương tác gián tiếp qua Redis key, thư mục ổ đĩa cục bộ, hoặc hành vi runtime giữa Client JS và Controller chưa có integration test tự động.

### 2.1. Phân hệ Cột điểm Chuyên cần & Xem xét điểm (`FEAT-P6-02`)

| Thành phần thay đổi | Thành phần gọi đến (Callers) | Thành phần được gọi (Callees) | Bằng chứng & Vị trí |
|---|---|---|---|
| `IAttendanceScoreReviewService` / `AttendanceScoreReviewService` | `GradesController` (`:22,30`), `_Layout.cshtml` (`:4,10`), `_LayoutMobileHeader.cshtml` (`:4,8`), DI `ServiceCollectionExtensions` (`:227`), `AttendanceScoreReviewTests` **[Xác nhận được]** | `ParishDbContext`, `IRedisAttendanceReviewService`, `IGradeCalculationService`, `ICacheService`, `AttendanceHybridFormulaEngine`, `ILogger` **[Xác nhận được]** | `AttendanceScoreReviewService.cs:18-45`; `GradesController.cs:745-918`; `_Layout.cshtml:4-10` |
| `IRedisAttendanceReviewService` / `RedisAttendanceReviewService` | `AttendanceScoreReviewService` (`:23,37`), DI (`:226`), `AttendanceScoreReviewTests` **[Xác nhận được]** | `StackExchange.Redis` (`IConnectionMultiplexer` via `_redisConnectionString`), `ConcurrentDictionary` fallback, `ILogger` **[Xác nhận được]** | `RedisAttendanceReviewService.cs:16-40`; `AttendanceScoreReviewTests.cs:214` |
| `AttendanceHybridFormulaEngine` | `AttendanceScoreReviewService` (`:455,745,800`), `AttendanceScoreReviewTests` **[Xác nhận được]** | Pure C# calculation logic **[Xác nhận được]** | `AttendanceHybridFormulaEngine.cs:12`; `AttendanceScoreReviewTests.cs:63,121,426` |
| `IGradeCalculationService` / `GradeCalculationService` | `GradesController.Index` (`:244,245,250,251`), `AttendanceScoreReviewService`, `AttendanceScoreReviewTests` **[Xác nhận được]** *(các caller cũ như `SacramentEvaluationService`, `PromotionEvaluationService`, `StaffStudentLookupService` tiếp tục dùng overload 2 tham số cũ)* | `GradeConfiguration.ScoreTypeAttendance` **[Xác nhận được]** | `IGradeCalculationService.cs:13-18`; `GradesController.cs:244-251` |
| `GradesController` (Actions mới & `Index`) | `Views/Grades/AttendanceScoreReview.cshtml`, `wwwroot/js/attendance-score-review.js`, `Views/Grades/Index.cshtml`, `FeatureNavigationService` (`ACD_ATTENDANCE_SCORE_REVIEW`), `_Layout.cshtml`, `_LayoutMobileHeader.cshtml` **[Xác nhận được]** | `IAttendanceScoreReviewService`, `IGradeCalculationService`, `ParishDbContext`, `ICacheService`, `IClassEvaluationService` **[Xác nhận được]** | `GradesController.cs:19-36,244-299,743-920` |
| `AttendanceGradingConfig` & `GradeAuditLog` | `ParishDbContext` (`DbSet`, `:77-78`), `AttendanceScoreReviewService`, `AttendanceScoreReviewTests` **[Xác nhận được]** | `AcademicYear`, `ClassRoom`, `Enrollment`, `GradeConfiguration`, `GradeRecord`, `User` **[Xác nhận được]** | `ParishDbContext.cs:77-78`; `AttendanceGradingConfig.cs`; `GradeAuditLog.cs` |

### 2.2. Phân hệ In-App Popup Banner & Media Cache (`FEAT-EVT-POPUP`)

| Thành phần thay đổi | Callers | Callees | Bằng chứng & Vị trí |
|---|---|---|---|
| `IInAppPopupService` / `InAppPopupService` | `HomeController.ActivePopup` (`:16,23,165`), `PopupAdminController` (`:32-548`), DI `ServiceCollectionExtensions` (`:231`) **[Xác nhận được]** | `ParishDbContext` (`InAppPopups`, `InAppPopupBackgroundSchedules`), `ICacheService` (`CacheKeys.ActivePopupConfig`), `PopupPriorityLevel` **[Xác nhận được]** | `InAppPopupService.cs:14-25`; `HomeController.cs:162-167`; `PopupAdminController.cs:32-548` |
| `IPopupBannerCacheService` / `PopupBannerCacheService` | `CloudMediaController.File` (`:27,33,91`), `PopupAdminController` (`:32-548`), Hangfire `RecurringJob` trong `Program.cs` (`:218-229`), DI (`:232`) **[Xác nhận được]** | `ParishDbContext`, `IGoogleDriveStorageService` (`CheckFileExistsOnDriveAsync`, `EnsureLocalFileSyncedToDriveAsync`, `DeleteFileOnDriveOnlyAsync`), `IWebHostEnvironment`, `GoogleDriveOptions` **[Xác nhận được]** | `PopupBannerCacheService.cs:18-35`; `Program.cs:218-229`; `CloudMediaController.cs:89-95` |
| `PopupAdminController` | `Views/Admin/PopupManager.cshtml`, `_Layout.cshtml` (`:502-503`), `_LayoutMobileHeader.cshtml` (`:186`) **[Xác nhận được]** | `IInAppPopupService`, `IPopupBannerCacheService`, `IGoogleDriveStorageService`, `ParishDbContext` **[Xác nhận được]** | `PopupAdminController.cs:17-620` |
| `CloudMediaController.File` | `_InAppPopupModal.cshtml`, `wwwroot/js/popup-banner.js`, `PopupManager.cshtml` (ảnh `BANNER_BG` qua `/media/{id}` hoặc `/CloudMedia/File/{id}`) **[Xác nhận được]**; các Razor View cũ dùng `/CloudMedia/File/{id}` **[Suy luận kiến trúc]** | `ParishDbContext`, `IPopupBannerCacheService.TryOpenLocalBanner`, `IGoogleDriveStorageService.DownloadAsync` **[Xác nhận được]** | `CloudMediaController.cs:37-105` |
| `HomeController.ActivePopup` & `Privacy` | `wwwroot/js/popup-banner.js` gọi `/Home/ActivePopup` **[Xác nhận được]** | `IInAppPopupService.GetActivePopupsForRequestAsync` **[Xác nhận được]** | `HomeController.cs:160-173` |
| `InAppPopup` & `InAppPopupBackgroundSchedule` | `ParishDbContext` (`DbSet`, `:81-82`), `InAppPopupService`, `PopupBannerCacheService`, `PopupAdminController`, `PopupManagerViewModel` **[Xác nhận được]** | `CloudMediaFile` (`DefaultBgCloudFileId`, `CloudFileId`), `ISoftDelete` **[Xác nhận được]** | `InAppPopup.cs:78-170`; `ParishDbContext.cs:81-82` |

### 2.3. Phân hệ Admin Logs, Google Drive & Telemetry (`FEAT-P5-08` mở rộng)

| Thành phần thay đổi | Callers | Callees | Bằng chứng & Vị trí |
|---|---|---|---|
| `IRestoredDriveLogService` / `RestoredDriveLogService` + `RestoredLogCleanupBackgroundService` | `LogsController` (`:26,61,386-435,HealthStats`), DI `ServiceCollectionExtensions` (`:165-166`) **[Xác nhận được]** | `IServiceScopeFactory` (resolve `IGoogleDriveStorageService` / `ParishDbContext`), `IWebHostEnvironment` (`PrivateUploads/restored_logs`) **[Xác nhận được]** | `RestoredDriveLogService.cs:17-35,584-592`; `LogsController.cs:383-446` |
| `IGoogleDriveStorageService` / `GoogleDriveStorageService` | `PopupBannerCacheService`, `CloudMediaController`, `PopupAdminController`, `GoogleDriveStorageServiceTests` **[Xác nhận được]** *(cùng các caller hiện hữu ở Phase 5.8)* | Google Drive v3 API, `CloudMediaFile`, `DriveFileCheckStatus` **[Xác nhận được]** | `IGoogleDriveStorageService.cs:14-16`; `GoogleDriveStorageService.cs:611-785` |
| `SystemMetricsCollector` (`GetDetailedMemoryMetrics`, `GetDiskStorageMetrics`) | `LogsController.HealthStats` **[Xác nhận được]** | `System.Diagnostics.Process`, `System.GC`, `System.IO.DriveInfo` **[Xác nhận được]** | `SystemMetricsCollector.cs:117-175`; `LogsController.cs:836-855` |
| `LogRetentionBackgroundService` | Hangfire / HostedService runtime **[Xác nhận được]** | Dọn `PrivateUploads/restored_logs` quá 10 phút **[Xác nhận được]** | `LogRetentionBackgroundService.cs` |

### 2.4. Giao diện Toàn cục & Điều hướng (`Desktop UI` & `Mobile UI`)

| Thành phần thay đổi | Callers / Consumers | Phụ thuộc | Bằng chứng |
|---|---|---|---|
| `_Layout.cshtml` & `wwwroot/css/desktop-sidebar.css` & `_LayoutMobileHeader.cshtml` | Tất cả MVC Views sử dụng `_Layout.cshtml` **[Xác nhận được]** | `IAttendanceScoreReviewService`, `_InAppPopupModal.cshtml`, `popup-banner.js`, `PopupAdminController`, `GradesController.AttendanceScoreReview` **[Xác nhận được]** | `_Layout.cshtml:4-57,258-604,1124-1128`; `_LayoutMobileHeader.cshtml:4-187` |

---

## 3. Các Feature và Module Bị Ảnh hưởng (Có Bằng chứng)

| Module / Feature | Mức độ Ảnh hưởng | Tác động Xác nhận Từ Mã Nguồn |
|---|---|---|
| **Module `Grades` & `FEAT-P6-02`** | **HIGH** | Thêm luồng xem xét/chạy thử Redis/chốt điểm chuyên cần (`AttendanceScoreReview`), thay đổi hành vi `GradesController.Index` bắt buộc có điểm chuyên cần khi tính ĐTB HK, thêm 2 bảng DB và 9 actions. |
| **Feature mới `FEAT-EVT-POPUP` & `CloudMedia`** | **HIGH** | Bổ sung toàn bộ hệ thống Popup Banner sự kiện theo Mùa/Tuần, 2 bảng DB, `PopupAdminController`, `HomeController.ActivePopup`, 2 Hangfire jobs, mở `[AllowAnonymous]` cho `CloudMediaController.File` riêng `BANNER_BG` kèm route `/media/{id:long}` đọc local disk cache. |
| **Module `Admin Logs` (`FEAT-P5-08`)** | **MEDIUM** | Bổ sung khôi phục & xem tạm log nén từ Google Drive (TTL 10 phút tại `restored_logs`), `RestoredLogCleanupBackgroundService`, hiển thị chi tiết RAM/Disk trong `Logs/Index` & `HealthStats`, và 5 unit test cho `GoogleDriveStorageService`. |
| **Giao diện Desktop & Navigation (`_Layout`, `FeatureNavigationService`)** | **MEDIUM** | Tái thiết kế sidebar Desktop (`desktop-sidebar.css`), bổ sung card `ACD_ATTENDANCE_SCORE_REVIEW`, menu `PopupAdmin`, và nhúng `_InAppPopupModal` toàn cục. |
| **Module `Home` (`/Home/Privacy`)** | **LOW** | Bổ sung action `Privacy` và `Views/Home/Privacy.cshtml`. |

---

## 4. Thông tin Thiếu & Cần Xác minh (`NEEDS_VERIFICATION`)

1. **Tình trạng thực thi SQL Scripts trên PostgreSQL thực tế:**
   - Có 4 SQL scripts mới trong `script/` (`20261208_*`, `20261218_*`, `20261219_*`) nhưng không có EF Core Migration tương ứng trong `Migrations/`. Cần xác nhận các script này đã được chạy trên môi trường đích trước khi vận hành.
2. **Khoảng chênh `03-CODE-INDEX/` từ `2a3263d` đến `37a30f3`:**
   - `KNOWLEDGE-BASELINE.json` vẫn giữ `lastIndexedCommit = "2a3263d"`. Đợt cập nhật Knowledge tiếp theo cần quét cả phần tồn đọng `2a3263d..37a30f3` lẫn các thành phần mới trong `6e2b975..00c6049`.
3. **Kiểm thử tích hợp cho `FEAT-EVT-POPUP` và `RestoredDriveLogService`:**
   - Trong `tests/ManagerStudentCaltholic.Tests/` đã có test cho `AttendanceScoreReview` và `GoogleDriveStorageService`, nhưng chưa có unit/integration test cho `InAppPopupService`, `PopupBannerCacheService`, `PopupAdminController`, `CloudMediaController` (`BANNER_BG`), và `RestoredDriveLogService`.
