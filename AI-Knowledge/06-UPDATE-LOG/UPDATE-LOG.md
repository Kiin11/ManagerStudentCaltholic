# AI-KNOWLEDGE UPDATE LOG

## Lịch sử Cập nhật (Changelog)

### Phiên cập nhật: Mục 2.3 — Sắp xếp lại 5 phân khu theo tần suất sử dụng, thêm lối vào In ấn báo cáo & hiển thị phiên bản website
- **Thời gian cập nhật:** `2026-12-22T22:00:00+07:00`
- **Nội dung chính:**
  - **Hiển thị phiên bản website đang chạy (`AppVersionInfo`):** Đọc version từ biến môi trường / file `.env` (`APP_IMAGE_TAG`, `APP_VERSION`) hoặc fallback sang `appsettings.json` (`AppInfo:ImageTag` / `AppInfo:Version`); bỏ hardcode `<Version>3.5.0</Version>` trong `ManagerStudentCaltholic.csproj`. Tự động rút gọn tag theo chuẩn (vd: `parish-app-v1.26.6-9.3` → `26.6.9.3`, `parish-app-v1.26.6.9` → `26.6.9`, `27.01.1` → `27.01.1`). Truyền `--build-arg APP_IMAGE_TAG` trong `Dockerfile`, `.github/workflows/build-push-ghcr.yml`, `scripts/build-push.ps1`, `scripts/build-push.sh`. Hiển thị tại Workspace Hero (`Views/Home/Index.cshtml`), Desktop Sidebar footer (`_Layout.cshtml`), Mobile Offcanvas footer (`_LayoutMobileHeader.cshtml`), trang System Health (`Views/Logs/Index.cshtml`), và endpoint `GET /health` (`version`, `imageTag`).
  - **Thêm lối vào In ấn báo cáo (`/PrintReports/Index` & `ACD_PRINT_REPORTS`):** Bổ sung `PrintReportsIndexViewModel`, `PrintClassOptionDto`, action `PrintReportsController.Index` (lọc lớp theo vai trò) và view `Views/PrintReports/Index.cshtml` (3 thẻ in Phiếu điểm A5, Giấy khen A4, Chứng chỉ Bí tích A4). Đồng bộ menu trên Desktop Sidebar (`#collapseHocVu`, ẩn với `ProbationaryTeacher`) và `_GuideAcademic.cshtml`.
  - **Sắp xếp lại 5 phân khu theo tần suất sử dụng & nhóm hiển thị (`GroupTitle`):** Cập nhật `SortOrder` trong `FeatureNavigationService` cho `ATTENDANCE` (đưa `ATT_ABSENCE_REQ` lên vị trí 3), `ACADEMIC` (Nhóm Lớp & Học sinh 1–4, Nhóm Điểm & In ấn 5–7), `SACRAMENT` (Sổ bộ & Xét duyệt 1–2, Theo mùa 3–4), `GOVERNANCE` (Nhóm Nhân sự & Quyền 1–3, Nhóm Hệ thống 4–6); bổ sung `GroupTitle` trên `FeatureActionCardDto` và render tiêu đề nhóm con tại `Views/Home/Index.cshtml`.
  - **SQL Script (pgAdmin):** Tạo mới `script/20261222_FeaturePermissionRules_Section23_ReorderAndPrintReports.sql`.
  - **Unit Tests:** Mở rộng `tests/ManagerStudentCaltholic.Tests/FeatureNavigationCleanupTests.cs`.

---

### Phiên cập nhật: Mục 2.2 — Đưa Executive Dashboard lên vị trí nổi bật & đồng bộ quyền `ProbationaryTeacher`
- **Thời gian cập nhật:** `2026-12-22T21:55:00+07:00`
- **Nội dung chính:**
  - **Đưa `GOV_DASHBOARD` (`/Dashboard/Index`) lên đầu phân khu `COMMON`:** Cập nhật `FeatureNavigationService` chuyển `GOV_DASHBOARD` sang `MasterCode = "COMMON"`, `SortOrder = 1` (tự động migrate bản ghi cũ trong DB) và đánh lại `SortOrder` cho `COMMON` (1–6) & `GOVERNANCE` (1–6).
  - **Tăng khả năng tiếp cận Dashboard cho lãnh đạo (`Admin`, `SpiritualDirector`, `ExecutiveBoard`, `BranchHead`):** Thêm nút nhanh `Dashboard` trên hero `Views/Home/Index.cshtml`; đưa `Dashboard` lên mục cấp 1 ngay dưới `Trang chủ` trên Desktop Sidebar (`Views/Shared/_Layout.cshtml`, bỏ khỏi `#collapseKhac`); đưa `Executive Dashboard` lên nhóm `Lối Tắt Nhanh` trong `Views/Shared/_LayoutMobileHeader.cshtml`; gỡ `"Dashboard"` khỏi switch arm `"GOVERNANCE"` trong `_Layout.cshtml` & `_LayoutMobileBottomNav.cshtml`.
  - **Đồng bộ vai trò `ProbationaryTeacher` trong biến `isStaff`:** Bổ sung `User.IsInRole(UserRole.ProbationaryTeacher)` tại `_LayoutMobileHeader.cshtml`, `_LayoutMobileBottomNav.cshtml`, và `_Layout.cshtml`.
  - **SQL Script (pgAdmin):** Tạo mới `script/20261222_FeaturePermissionRules_PromoteDashboardToCommon.sql` (idempotent, chuẩn PostgreSQL).
  - **Unit Tests:** Mở rộng `tests/ManagerStudentCaltholic.Tests/FeatureNavigationCleanupTests.cs`.

---

### Phiên cập nhật: Mục 2.1 — Dọn dẹp tính năng UI, Ẩn/Hiện theo mùa, Gom Hangfire & Gỡ chỉ mục cũ `StudentPlacementController`
- **Thời gian cập nhật:** `2026-12-22T21:40:00+07:00`
- **Nội dung chính:**
  - **Xác nhận xóa `StudentPlacementController`:** Controller cũ đã được gỡ bỏ từ commit `42fcf9b` (`SEC-01`, có unit test xác nhận); dọn sạch 4 chỉ mục lỗi thời còn sót trong `AI-Knowledge` (`PROJECT-INVENTORY.json`, `SOURCE-INVENTORY.md`, `FILE-INDEX.jsonl`, `SYMBOL-INDEX.jsonl`). Giữ nguyên `IStudentPlacementService` / `StudentPlacementService`.
  - **Ẩn 3 thẻ Công khai Phụ huynh khỏi Dashboard nhân sự (`COMMON`):** Chuyển `COM_LOOKUP`, `COM_REGISTRATION`, `COM_REG_STATUS` sang token `GUEST` (chỉ hiển thị cho Khách chưa đăng nhập / vai trò `Parent`, ẩn cả với `Admin` trên Dashboard nhân sự). Bổ sung thanh liên kết gọn `"Xem cổng Phụ huynh"` tại `Views/Home/Index.cshtml`.
  - **Xóa thẻ trùng `ACD_ATTENDANCE_DIRECT` (`ACADEMIC`):** Gỡ khỏi `FeatureNavigationService` (tự động xóa bản ghi cũ trong DB), đánh lại `SortOrder` 1–6 cho phân khu `ACADEMIC`, và bỏ nút trùng `"Điểm Danh"` trong `Views/Home/Guides/_GuideAcademic.cshtml`.
  - **Cơ chế bật/ẩn theo mùa (`FeatureSeasonMode`):** Bổ sung `SeasonMode` (`ALWAYS | START_OF_YEAR | END_OF_YEAR | CUSTOM_RANGE`), `VisibleFromDate`, `VisibleToDate` trên `FeaturePermissionRule`, `ParishDbContext`, `FeatureNavigationService` (`ResolveSeasonalWindow`, `IsRuleInSeason`, `GetSeasonallyActiveFeatureCodesAsync`), `FeaturePermissionsController` và `Views/FeaturePermissions/Index.cshtml`. Áp dụng mặc định cho `COM_REGISTRATION`, `COM_REG_STATUS`, `SAC_ADMISSIONS` (`START_OF_YEAR`), `SAC_PROMOTION`, `GOV_ROTATION` (`END_OF_YEAR`) và đồng bộ ẩn/hiện trên Desktop Sidebar, Mobile Header và Guides.
  - **Gom lối vào Hangfire vào `/Admin/Logs`:** Bỏ link `/Admin/Hangfire` khỏi dropdown Avatar trên topbar Desktop (`Views/Shared/_Layout.cshtml`), cập nhật nhãn link nhật ký và nổi bật nút **Quản Lý Hàng Đợi (Hangfire)** tại `Views/Logs/Index.cshtml`.
  - **SQL Script (pgAdmin):** Tạo mới `script/20261222_FeaturePermissionRules_CleanupAndSeasonal.sql` (idempotent, chuẩn PostgreSQL).
  - **Unit Tests:** Tạo mới `tests/ManagerStudentCaltholic.Tests/FeatureNavigationCleanupTests.cs`.

---

### Phiên cập nhật: Đồng bộ `FEAT-EVT-POPUP`, `Upgrade Dashboard Admin`, `Desktop Sidebar` & `FEAT-P6-02` (`6e2b975..00c6049`)
- **Thời gian cập nhật:** `2026-12-19T09:22:15+07:00`
- **Commit mục tiêu:** `00c6049` (`fix button close inapp banner`)
- **Phạm vi đồng bộ:**
  - `05-FEATURES/FEAT-EVT-POPUP-INAPP-BANNER.md` *(NEW FILE)*: Đặc tả đầy đủ In-App Popup Banner sự kiện & Lịch ảnh nền Mùa/Tuần (`InAppPopup`, `InAppPopupBackgroundSchedule`, `PopupAdminController`, `InAppPopupService`, `PopupBannerCacheService`, `HomeController.ActivePopup`, `CloudMediaController` route `/media/{id:long}` `[AllowAnonymous]` cho `BANNER_BG`, 2 Hangfire RecurringJobs `00:00` & `02:00` UTC+7).
  - `05-FEATURES/FEAT-P5-08-GOOGLE-DRIVE-STORAGE-AND-LOG-BACKJOB.md` & `05-FEATURES/FEAT-P5-02-MOBILE-FIRST-UI.md`: Bổ sung `GoogleDriveStorageService` methods mới, `GoogleDriveStorageServiceTests`, `desktop-sidebar.css` và các menu mới trên `_LayoutMobileHeader.cshtml`.
  - `02-DATABASE/` (`DATABASE-OVERVIEW.md`, `TABLE-INDEX.json`, `TABLE-RELATIONSHIPS.md`): Bổ sung `InAppPopups` & `InAppPopupBackgroundSchedules` (`48 DbSets`), cập nhật quan hệ `FEAT-P6-02` & `FEAT-EVT-POPUP` và Mermaid ERD.
  - `00-OVERVIEW/` (`PROJECT.md`, `ARCHITECTURE.md`, `SOURCE-INVENTORY.md`, `PROJECT-INVENTORY.json`) & `04-INTEGRATIONS/` (`INTEGRATION-OVERVIEW.md`, `EXTERNAL-APIS.md`) & `AI-KNOWLEDGE-STRUCTURE.md`: Đồng bộ 31 tệp mới (`240` tệp trong `SOURCE-INVENTORY.md`), 2 Hangfire jobs mới, `RestoredLogCleanupBackgroundService`, `CacheKeys.ActivePopupConfig` (`system:active_popup_config`) và `Desktop Sidebar`.
  - `03-CODE-INDEX/*.jsonl`: Bổ sung `31` file mới vào `FILE-INDEX.jsonl`, `25` symbol mới vào `SYMBOL-INDEX.jsonl`, `26` route mới vào `ROUTE-INDEX.jsonl` và `12` cạnh phụ thuộc mới vào `DEPENDENCY-INDEX.jsonl`.
  - `06-UPDATE-LOG/`: Cập nhật `CHANGE-ANALYSIS.md`, `IMPACT-ANALYSIS.md`, `KNOWLEDGE-UPDATE-PLAN.md`, `AFFECTED-FILES.json`, `KNOWLEDGE-BASELINE.json`, `UPDATE-LOG.md`, `PENDING-UPDATES.md` và `UPDATE-REPORT.md`.

---

### Phiên cập nhật: Hoàn tất triển khai `FEAT-P6-02` — Xem xét, Gợi ý & Chốt Điểm Chuyên Cần (`TASK-ATT-01` ➔ `TASK-ATT-07`)
- **Thời gian cập nhật:** `2026-12-08T09:57:00+07:00`
- **Mục tiêu:** Triển khai đầy đủ 7 sub-tasks (`TASK-ATT-01` ➔ `TASK-ATT-07`) của tính năng Xem xét, Gợi ý & Chốt điểm Chuyên cần vào Bảng điểm Học kỳ trên cả Web App (Desktop) và Web Mobile (Mobile-First).
- **Danh sách mã nguồn đã tạo mới / cập nhật:**
  - Entities & DbContext: `Models/Entities/AttendanceGradingConfig.cs` *(NEW)*, `Models/Entities/GradeAuditLog.cs` *(NEW)*, `Models/Entities/GradeConfiguration.cs` (`ScoreTypeAttendance = "ATTENDANCE"`), `Data/ParishDbContext.cs` (`46 DbSets`).
  - DTOs & ViewModels: `Models/DTOs/AttendanceScoreReviewDtos.cs` *(NEW)*, `Models/ViewModels/GradeViewModels.cs`.
  - Services & DI: `Services/AttendanceHybridFormulaEngine.cs` *(NEW)*, `Interface/Services/IRedisAttendanceReviewService.cs` *(NEW)*, `Services/RedisAttendanceReviewService.cs` *(NEW — `dryrun:*` & `draft:attendance_score:*`, TTL 12h, `SCAN` + `DEL`, cô lập hoàn toàn khỏi `ATT:*`)*, `Interface/Services/IAttendanceScoreReviewService.cs` *(NEW)*, `Services/AttendanceScoreReviewService.cs` *(NEW)*, `Interface/Services/IGradeCalculationService.cs` & `Services/GradeCalculationService.cs` (Patch #7: bắt buộc cột & điểm `ATTENDANCE` mới tính ĐTB HK), `Services/FeatureNavigationService.cs` (`ACD_ATTENDANCE_SCORE_REVIEW` chỉ hiện cho `Admin` & `Teacher` giữ `HEAD`), `Extensions/ServiceCollectionExtensions.cs`.
  - **Controller & Views (Desktop + Mobile):** `Controllers/GradesController.cs` (10 action `FEAT-P6-02`, chặn xóa cột `ATTENDANCE`, chặn nhập inline trực tiếp vào cột `ATTENDANCE` tại `SaveSingleCell` bắt buộc chuyển sang `/Grades/AttendanceScoreReview`, tự kế thừa cột Chuyên cần khi sửa điểm thành phần khác), `Views/Grades/Index.cshtml` (cột Chuyên cần chỉ đọc trên cả Desktop & Mobile, bấm chuyển thẳng sang màn hình Xem xét điểm Chuyên cần đúng `studentId`), `Views/Grades/AttendanceScoreReview.cshtml` *(NEW — hỗ trợ đầy đủ 5 trạng thái Lễ Chúa Nhật gồm `Xếp hàng` / `LINED_UP`)*, `wwwroot/js/attendance-score-review.js` *(NEW)*, `Views/Shared/_Layout.cshtml`, `Views/Shared/_LayoutMobileHeader.cshtml`.
  - Unit Tests: `tests/ManagerStudentCaltholic.Tests/AttendanceScoreReviewTests.cs` *(NEW — 8 bộ test)*.
- **Kiểm định:** `dotnet test tests/ManagerStudentCaltholic.Tests/ManagerStudentCaltholic.Tests.csproj --no-restore` $\rightarrow$ **`0 Warning(s)`, `0 Error(s)`, `49/49` tests PASS**.
- **Tài liệu `AI-Knowledge` đã đồng bộ:** `05-FEATURES/FEAT-P6-02-ATTENDANCE-SCORE-COLUMN-AND-REVIEW.md`, `02-DATABASE/DATABASE-OVERVIEW.md`, `02-DATABASE/TABLE-INDEX.json`, `06-UPDATE-LOG/PENDING-UPDATES.md`, `06-UPDATE-LOG/UPDATE-LOG.md`.

---

### Phiên cập nhật: Tạo tài liệu đặc tả & SQL Script pgAdmin cho Cột điểm Chuyên cần theo Học kỳ (`FEAT-P6-02`)
- **Thời gian cập nhật:** `2026-12-08T09:35:00+07:00`
- **Mục tiêu:** Biên soạn tài liệu đặc tả tính năng **Xem xét, Gợi ý & Chốt Điểm Chuyên Cần vào Bảng điểm Học kỳ** (`FEAT-P6-02`, trạng thái `PLANNED / DESIGN SPECIFICATION`) đối chiếu trực tiếp với mã nguồn thực tế, kèm SQL script PostgreSQL (chuẩn pgAdmin, idempotent) tạo cột điểm Chuyên cần theo Học kỳ 1 & Học kỳ 2.
- **Nội dung chính đã ghi nhận & tạo mới:**
  1. **Đặc tả nghiệp vụ & đối chiếu Source Code (`FEAT-P6-02`):** Ánh xạ chính xác các yêu cầu 5 bước (Patch #1–#7) vào codebase hiện hành: cặp bảng `GradeConfigurations` (`ScoreType = 'ATTENDANCE'`, `IsRequired = true`) + `GradeRecords`, vai trò Chủ nhiệm `ClassTeachers.RoleInClass = 'HEAD'` (chặn `MEMBER`/`DEPUTY`/`ProbationaryTeacher`), khóa sổ `Classes.IsGradeLocked`, múi giờ `UTC+7` qua `VietnamTimeHelper`, Redis TTL 12h (`dryrun:*` & `draft:attendance_score:*`) cô lập hoàn toàn khỏi `ATT:*`, quy tắc bắt buộc cột Chuyên cần khi tính ĐTB HK, Hybrid Formula Schema và Responsive Desktop/Mobile (`FEAT-P5-02`).
  2. **SQL Script PostgreSQL / pgAdmin (`script/20261208_GradeConfigurations_AttendanceScoreColumn_Semester.sql`):** Tạo Partial Unique Index chống trùng cột `ATTENDANCE`, khối `DO $$` idempotent khởi tạo cột `"Chuyên cần"` theo HK1 & HK2 (hỗ trợ `PER_CLASS` và `GLOBAL_ALL`, cấu hình `WeightFactor` 1–3), tạo bảng `AttendanceGradingConfigs` & `AttendanceScoreAuditLogs`, đồng bộ nút `ACD_ATTENDANCE_SCORE_REVIEW` trong `FeaturePermissionRules` và truy vấn kiểm chứng cuối script.
- **Danh sách tệp tạo mới / cập nhật:**
  - `AI-Knowledge/05-FEATURES/FEAT-P6-02-ATTENDANCE-SCORE-COLUMN-AND-REVIEW.md` *(NEW FILE)*
  - `script/20261208_GradeConfigurations_AttendanceScoreColumn_Semester.sql` *(NEW FILE)*
  - `AI-Knowledge/AI-KNOWLEDGE-STRUCTURE.md` *(Modified)*
  - `AI-Knowledge/06-UPDATE-LOG/PENDING-UPDATES.md` *(Modified)*
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-LOG.md` *(Modified)*

---

### Phiên cập nhật: Đồng bộ Bảo mật, Đồng thời, Múi giờ, Hiệu năng (`Fix-Sec-Inf` / PR `#99`) & OAuth2 Drive (`37a30f3`)
- **Thời gian cập nhật:** `2026-11-24T12:32:00+07:00`
- **Commit nguồn (`main`):** `37a30f3` (`feat(storage): add OAuth2 Refresh Token auth mode for personal Google Drive quota`), nối tiếp `e147f88` (`Merge pull request #99 from Kiin11/Fix-Sec-Inf`), `997507f` và nhánh `Fix-Sec-Inf` (`9eeafed` ➔ `dbd1571`).
- **Mục tiêu:** Đồng bộ tài liệu kiến trúc, quy chuẩn lập trình, chỉ mục mã nguồn, tích hợp, module điểm danh và đặc tả tính năng từ `91` tệp thay đổi (`9 Added`, `78 Modified`, `4 Deleted`) trong phạm vi `e183ccd..HEAD` (`e147f88`).
- **Nội dung mã nguồn đã triển khai & xác minh:**
  1. **4 Helper Nền tảng & Bộ Test xUnit (`tests/ManagerStudentCaltholic.Tests`):** `VietnamTimeHelper` (múi giờ UTC+7 `Asia/Ho_Chi_Minh`), `AgeValidationHelper` (ràng buộc `>= 18` tuổi & năm nhuận `29/02`), `FileUploadSecurityHelper` (Magic Bytes, safe MIME, `TryResolveContainedPath`), `StaffSelfActionGuard` (chặn tự thao tác `LinkedStudentId`); `41/41` unit tests pass.
  2. **Chống IDOR, Tự thao tác & Củng cố Phân quyền (`SEC-APP-01`, `02`, `04`):** Siết `HomeController` (`[Authorize(Policy = "RequireStaff")]` + lọc phạm vi trước cache 360 trong `StaffStudentLookupService`), `CloudMediaController` (kiểm tra `AVATAR`, `CSP: sandbox` PDF, `attachment` cho `ABSENCE_DOC`), `AttendanceController` / `RedisAttendanceService`, `GradesController` / `ClassEvaluationService`, `SacramentsController` / `SacramentEvaluationService` (`batchId` & allow-list `grade`), `LessonPlansController` / `ClassCurriculumService` (`versionId` & fail-closed `ClassRoom == null`), `ClassesController`, `MassCampaignService`, `GradePermissionService`, `AccountController`, `UsersController`, `GovernanceController`, `StudentsController`.
  3. **Anti-Abuse, XSS & Upload Security (`SEC-APP-03`, `05`, `06`):** Redis lockout (`ICacheService`) cho `/TraCuu`, `/Absence`, `/PublicRegistration`, `WebsiteUrlHoneypot`, gộp thông báo lỗi chung, chặn trùng/quá 5 đơn nghỉ phép; thay `@Html.Raw`/unescaped `innerHTML` trên 18 views & 2 file JS; kiểm tra magic bytes + `WebP` re-encode; bật `GlobalLimiter` (`200 req/min/IP`), thu hẹp `ReverseProxy` qua `appsettings.json`, chuẩn hóa `GetClientIpKey`.
  4. **Đồng thời Offline/Undo, Logic Học vụ, Múi giờ & Hiệu năng (`LOG-CON-01..02`, `LOG-BIZ-01..02`, `LOG-TZ-01`, `LOG-PERF-01`, `INF-CFG-01`):** Khóa phân dải `ExecuteWithPartitionsFlushLockAsync`, idempotency `ATT:OFFLINE:IDEMP:*`, retry `23505`, IndexedDB `DB_VERSION = 2`; khóa nguyên tử `ClassFlushLock -> ClassSheetLock` + grace `15s` + audit `QR_UNDO`; transaction `CreateExecutionStrategy` cho `IsGradeLocked` & `IsCurrent`; sửa `EvaluateGradeFormula` (`null != 0.0`) và chia cho 0 khi 0 buổi Chúa Nhật; streaming `Stream`/`PhysicalFile` (`IClassCurriculumService.GetVersionFileAsync`), SQL `GroupBy` báo cáo toàn xứ, giới hạn đọc tail log `5 MB`/`5.000` dòng, `64-stripe` `FolderLockStripes`, dọn file tạm `> 2h` và chuẩn hóa `dotnet_app` + `/health`.
- **Danh sách tài liệu `AI-Knowledge` đã cập nhật:**
  - `AI-Knowledge/00-OVERVIEW/PROJECT.md`
  - `AI-Knowledge/00-OVERVIEW/ARCHITECTURE.md`
  - `AI-Knowledge/00-OVERVIEW/CODING-RULES.md`
  - `AI-Knowledge/00-OVERVIEW/TECH-STACK.md`
  - `AI-Knowledge/00-OVERVIEW/SOURCE-INVENTORY.md`
  - `AI-Knowledge/00-OVERVIEW/PROJECT-INVENTORY.json`
  - `AI-Knowledge/01-MODULES/ATTENDANCE.md`
  - `AI-Knowledge/03-CODE-INDEX/FILE-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/SYMBOL-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/ROUTE-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/DEPENDENCY-INDEX.jsonl`
  - `AI-Knowledge/04-INTEGRATIONS/INTEGRATION-OVERVIEW.md`
  - `AI-Knowledge/04-INTEGRATIONS/EXTERNAL-APIS.md`
  - `AI-Knowledge/05-FEATURES/FAST-QR-CHECKIN-AND-OFFLINE-SYNC.md`
  - `AI-Knowledge/05-FEATURES/FEAT-P5-01-STAFF-QUICK-LOOKUP.md`
  - `AI-Knowledge/05-FEATURES/FEAT-P5-04-QR-SCANNER-UPGRADE.md`
  - `AI-Knowledge/05-FEATURES/FEAT-P5-07-CLASS-CURRICULUM-MANAGEMENT.md`
  - `AI-Knowledge/05-FEATURES/FEAT-P5-08-GOOGLE-DRIVE-STORAGE-AND-LOG-BACKJOB.md`
  - `AI-Knowledge/05-FEATURES/FEAT-P6-01-PROBATIONARY-TEACHER-AND-AFTERNOON-SESSION.md`
  - `AI-Knowledge/06-UPDATE-LOG/KNOWLEDGE-BASELINE.json`
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-LOG.md`
  - `AI-Knowledge/06-UPDATE-LOG/PENDING-UPDATES.md`
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-REPORT.md`

---

### Phiên cập nhật: Hoàn tất `FEAT-P5-08` — Lưu trữ Google Drive, Tối ưu ảnh WebP, Backjob Nén Log & Di chuyển Dữ liệu Cục bộ (`TASK-P5-08.0` ➔ `08.8`)
- **Thời gian cập nhật:** `2026-11-23T10:06:00+07:00`
- **Commit nguồn (`Phase-F5.8`):** `4589783` (hợp nhất từ `ed1518d`, `186cb6c`, `c7e53a8`, `6ca8177`, `d0c1fd5`)
- **Mục tiêu:** Đồng bộ tài liệu kiến trúc, cơ sở dữ liệu, tích hợp API, chỉ mục mã nguồn và đặc tả tính năng cho toàn bộ 9 sub-tasks của `FEAT-P5-08`.
- **Nội dung mã nguồn đã triển khai & xác minh (`50` files trong phạm vi `7e73fcb..4589783`):**
  1. **Hạ tầng lõi & Auth Proxy (`TASK-P5-08.0`):** `Google.Apis.Drive.v3` (`1.69.0.3769`), `Google.Apis.Auth` (`1.78.0`), `SixLabors.ImageSharp` (`3.1.12`); nâng giới hạn `KestrelServerOptions.Limits.MaxRequestBodySize` & `FormOptions.MultipartBodyLengthLimit` lên `30 MB`; `Dockerfile` tạo thư mục `PrivateUploads/{cloud_fallback,cloud_tmp,tmp_logs}`; `GoogleDriveOptions`, `CloudMediaFile` (`ISoftDelete`), `CloudMediaDtos`, `ParishDbContext` + `script/20261123_CloudMediaFiles_GoogleDrive_FeatP5_08.sql`, `GoogleDriveStorageService` (Resumable Upload, Shared Drive, `LOCAL_FALLBACK`), `ImageOptimizationService` (magic bytes, `Image.IdentifyAsync`, WebP lossy, strip EXIF/IPTC/XMP), `CloudMediaController` (`/CloudMedia/File/{id}` Auth Proxy theo 7 `Category`).
  2. **Giáo án & Cơ sở vật chất (`TASK-P5-08.1`, `08.2`):** `LessonPlansController` (`UploadDocument`, `DownloadDocument`, `DeleteDocument`), `ClassCurriculumService` (`SaveCurriculumAsync`, `GetVersionFileAsync`), `FacilitiesController.ReportIncident` (nén WebP `1600x1600` q78, `RoomIncidentReport.CloudImageFileId`).
  3. **Ảnh đại diện & Chứng nhận Bí tích (`TASK-P5-08.3`):** `AccountController.UploadAvatar` (WebP `512x512` q82, đồng bộ `LinkedStudentId`/`StudentId`), `StudentsController.UploadAvatar` / `PrintBadges` / `Details`, `ProfileHistoryService`, `SacramentsController` (`UploadCertificate`, `DeleteCertificate`, `GetRecords` gắn `Certificates`).
  4. **Bảng tin & Đơn xin phép nghỉ học (`TASK-P5-08.4`):** `AnnouncementsController` (`Index`, `Create` tối đa 5 tệp, `Delete`), `AbsenceController` (`SubmitRequestWithFile` `[AllowAnonymous]` + RateLimit, `Manage` gắn `AbsenceAttachments`), `Views/Lookup/Result.cshtml`.
  5. **Backjob Log, Admin UI & Di chuyển dữ liệu cũ (`TASK-P5-08.5` ➔ `08.8`):** `DriveLogUploadOptions`, `DriveLogUploadService` (`SemaphoreSlim`, bảo vệ file `.log` đang ghi theo `LocalRetentionDays`, nén GZip streaming `ArrayPool<byte>`, `AllowLocalFallback = false`), `DriveLogUploadBackgroundService` & `CronScheduleCalculator` (Cron múi giờ Việt Nam), `LogsController` (`TriggerDriveLogUpload`, `RetryFallbackSync`, `RunLocalMediaMigration`), `LocalMediaMigrationService` (4 bước A..D hỗ trợ `DryRun` & `DeleteLocalAfterVerified`), `Views/Logs/Index.cshtml`.
- **Danh sách tài liệu `AI-Knowledge` tạo mới / cập nhật:**
  - `AI-Knowledge/05-FEATURES/FEAT-P5-08-GOOGLE-DRIVE-STORAGE-AND-LOG-BACKJOB.md` *(NEW FILE)*
  - `AI-Knowledge/AI-KNOWLEDGE-STRUCTURE.md`
  - `AI-Knowledge/00-OVERVIEW/TECH-STACK.md`
  - `AI-Knowledge/02-DATABASE/DATABASE-OVERVIEW.md`
  - `AI-Knowledge/02-DATABASE/TABLE-RELATIONSHIPS.md`
  - `AI-Knowledge/02-DATABASE/TABLE-INDEX.json`
  - `AI-Knowledge/04-INTEGRATIONS/INTEGRATION-OVERVIEW.md`
  - `AI-Knowledge/04-INTEGRATIONS/EXTERNAL-APIS.md`
  - `AI-Knowledge/03-CODE-INDEX/FILE-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/SYMBOL-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/ROUTE-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/DEPENDENCY-INDEX.jsonl`
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-LOG.md`
  - `AI-Knowledge/06-UPDATE-LOG/KNOWLEDGE-BASELINE.json`
- **Ghi chú:** Kiểm định JSON/JSONL hợp lệ trên toàn bộ tệp JSON/JSONL cập nhật; giữ `lastIndexedCommit` ở `2a3263d` trong `KNOWLEDGE-BASELINE.json` và ghi `lastFeatureSyncCommit = 4589783` do các commit trung gian Phase 6/7 chưa quét lại toàn bộ `03-CODE-INDEX/`.

---

### Phiên cập nhật: Hoàn tất Phase 6 — `TASK-03` (Quản lý Lớp Chiều & Tuyển hứa) & `TASK-04` (Profile Lịch sử Kép)
- **Thời gian cập nhật:** `2026-11-20T14:07:00+07:00`
- **Mục tiêu:** Triển khai `7` sub-tasks còn lại của Phase 6 (`TASK-03.1` ➔ `TASK-04.3`), nâng tổng tiến độ lên `14/14` (`100,0%` — `10.50` ngày công) trên Google Sheet và đồng bộ trạng thái `COMPLETED` vào `AI-Knowledge/`.
- **Danh sách file source & view đã tạo/cập nhật:**
  - `ManagerStudentCaltholic/Controllers/ClassesController.cs` & `ManagerStudentCaltholic/Views/Classes/Index.cshtml` (`QuickCreateProbationaryClasses` tạo nhanh 4 lớp `Dự Bị 1..4` Ca Chiều, lọc & chặn tuyệt đối `ProbationaryTeacher` dạy các lớp Ca Chiều `Bao Đồng`/`Dự Bị`, hiển thị badge Ca học)
  - `ManagerStudentCaltholic/Controllers/UsersController.cs` & `ManagerStudentCaltholic/Views/Users/Index.cshtml` (hỗ trợ vai trò `ProbationaryTeacher` / `"GLV Dự Bị"` và khối `Dự Bị`)
  - `ManagerStudentCaltholic/Models/ViewModels/StudentViewModel.cs` (`FirstCommunionDate`, `BaoDongPromiseDate`, `CatechistPromiseDate`, `ProvisionProbationaryUserRequestDto`, `CatechistPromiseUpgradeRequestDto`, `CalculateAgeAtDate`)
  - `ManagerStudentCaltholic/Services/SacramentRegistryService.cs` (đồng bộ 2 chiều cả 4 mốc đầu với bảng `StudentSacramentRecords`)
  - `ManagerStudentCaltholic/Controllers/StudentsController.cs` & `ManagerStudentCaltholic/Views/Students/Index.cshtml` (cấp tài khoản `ProbationaryTeacher` từ hồ sơ thiếu nhi qua `ProvisionProbationaryAccount` chống trùng 1-1; form Tuyên hứa GLV `SaveCatechistPromiseAndUpgrade` chặn cứng `< 18` tuổi và nâng Role lên `Teacher` kèm `UserRoleHistories`; trang `Details`)
  - `ManagerStudentCaltholic/Models/ViewModels/UserProfileViewModel.cs`, `ManagerStudentCaltholic/Interface/Services/IProfileHistoryService.cs` *(NEW FILE)*, `ManagerStudentCaltholic/Services/ProfileHistoryService.cs` *(NEW FILE)*, `ManagerStudentCaltholic/Extensions/ServiceCollectionExtensions.cs`, `ManagerStudentCaltholic/Controllers/AccountController.cs` (hợp nhất lịch sử học tập & giảng dạy theo từng niên khóa + 5 Cột mốc Đức tin & Tuyên hứa)
  - `ManagerStudentCaltholic/Views/Shared/_ProfileDualTimelineAndMilestones.cshtml` *(NEW FILE)*, `ManagerStudentCaltholic/Views/Account/Profile.cshtml` (cả Mobile & Desktop), `ManagerStudentCaltholic/Views/Students/Details.cshtml` *(NEW FILE)* (Timeline kép 2 vế song song Lớp Học & Lớp Dạy + 5 Cột mốc Đức tin kèm tuổi & cảnh báo `< 18` tuổi)
- **Kiểm tra:** `dotnet build ManagerStudentCaltholic/ManagerStudentCaltholic.csproj --no-restore` (`0 Warning(s)`, `0 Error(s)`); Google Sheet `Tong Quan & Quy Tac` hiển thị `TASK-01`..`TASK-04` đều `100,0%` (`14/14` sub-tasks `Đã xong`).
- **Danh sách tài liệu `AI-Knowledge` đã cập nhật:**
  - `AI-Knowledge/05-FEATURES/FEAT-P6-01-PROBATIONARY-TEACHER-AND-AFTERNOON-SESSION.md`
  - `AI-Knowledge/06-UPDATE-LOG/PENDING-UPDATES.md`
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-LOG.md`

---

### Phiên cập nhật: Triển khai Phase 6 — `TASK-01` (Database & Migration) & `TASK-02` (Authorization & Policy)
- **Thời gian cập nhật:** `2026-11-20T13:46:00+07:00`
- **Mục tiêu:** Triển khai mã nguồn cho `7` sub-tasks đầu tiên của Phase 6 (`TASK-01.1` ➔ `TASK-02.3`), tạo script SQL chuẩn PostgreSQL chạy trực tiếp trên pgAdmin, đồng bộ trạng thái `Đã xong` lên Google Sheet và cập nhật tài liệu `AI-Knowledge/`.
- **Danh sách file source & script đã tạo/cập nhật:**
  - `ManagerStudentCaltholic/Models/Entities/UserRole.cs` (thêm `ProbationaryTeacher`, cập nhật `RoleGroups.Staff`, thêm `RoleGroups.TeachingStaff`)
  - `ManagerStudentCaltholic/Models/Entities/User.cs` (thêm `LinkedStudentId` & navigation `LinkedStudent`, giữ `StudentId` tương thích ngược)
  - `ManagerStudentCaltholic/Models/Entities/GradeLevel.cs` *(NEW FILE)* (hằng số khối gồm `Dự Bị` / `DU_BI`, `SessionMorning` / `SessionAfternoon`, 4 lớp chuẩn `Dự Bị 1..4`, helpers `IsAfternoonGrade`, `ResolveSession`, `IsAfternoonSession`)
  - `ManagerStudentCaltholic/Models/Entities/ClassRoom.cs` (thêm thuộc tính `Session` tự ánh xạ theo `GradeLevel`, giữ `Shift` tương thích ngược)
  - `ManagerStudentCaltholic/Models/Entities/Student.cs` (thêm `FirstCommunionDate`, `BaoDongPromiseDate`, `CatechistPromiseDate`)
  - `ManagerStudentCaltholic/Data/ParishDbContext.cs` (Fluent API cho `User.LinkedStudentId` 1-1 Unique Filtered Index, `ClassRoom.Session` & index, index `*PromiseDate` trên `Student`)
  - `ManagerStudentCaltholic/Extensions/ServiceCollectionExtensions.cs` (cập nhật Policy `RequireStaff`, tách thêm `RequireTeachingStaff` và `RequireOfficialTeacher`)
  - `ManagerStudentCaltholic/Services/FeatureNavigationService.cs` (đồng bộ `AllowedRolesCsv` từ `Teacher` sang `ProbationaryTeacher`, lọc lớp Ca Sáng cho Dự Bị, nhãn `"GLV Dự Bị"`)
  - `ManagerStudentCaltholic/Views/FeaturePermissions/Index.cshtml` (thêm tùy chọn vai trò `GLV Dự Bị` trên bảng phân quyền Master UI)
  - `ManagerStudentCaltholic/Interface/Services/IGradePermissionService.cs` & `ManagerStudentCaltholic/Services/GradePermissionService.cs` (khóa phạm vi Ca Sáng cho `ProbationaryTeacher`)
  - `ManagerStudentCaltholic/Controllers/GradesController.cs`, `ManagerStudentCaltholic/Services/ClassEvaluationService.cs`, `ManagerStudentCaltholic/Controllers/AttendanceController.cs` (ràng buộc Ca Sáng & chặn IDOR Ca Chiều)
  - `script/20261120_Users_Classes_Students_FeaturePermissionRules_Phase6.sql` *(NEW FILE)* (script SQL idempotent cho pgAdmin / PostgreSQL)
- **Kiểm tra:** `dotnet build ManagerStudentCaltholic/ManagerStudentCaltholic.csproj --no-restore` (`0 Warning(s)`, `0 Error(s)`); Google Sheet `Tong Quan & Quy Tac` hiển thị `TASK-01`: `100,0%`, `TASK-02`: `100,0%` (`7/14` sub-tasks `Đã xong`).
- **Danh sách tài liệu `AI-Knowledge` đã cập nhật:**
  - `AI-Knowledge/05-FEATURES/FEAT-P6-01-PROBATIONARY-TEACHER-AND-AFTERNOON-SESSION.md`
  - `AI-Knowledge/02-DATABASE/DATABASE-OVERVIEW.md`
  - `AI-Knowledge/02-DATABASE/TABLE-INDEX.json`
  - `AI-Knowledge/02-DATABASE/TABLE-RELATIONSHIPS.md`
  - `AI-Knowledge/06-UPDATE-LOG/PENDING-UPDATES.md`
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-LOG.md`

---

### Phiên cập nhật: Tạo tài liệu đặc tả Phase 6 — Phân tách Vai trò Dự Bị & Khối Chiều (`FEAT-P6-01` V3 Final)
- **Thời gian cập nhật:** `2026-11-20T13:25:00+07:00`
- **Mục tiêu:** Đọc đặc tả thiết kế Phase 6 từ Google Spreadsheet và biên soạn bộ tài liệu kiến trúc/nghiệp vụ vào `AI-Knowledge/` ở trạng thái `PLANNED / DESIGN SPECIFICATION` (chưa chỉnh sửa source code C# hay Database).
- **Nguồn dữ liệu:** Google Spreadsheet Phase 6 (`1q04ZBxPKqJu8r2XFFdQwm2NAHkOPiEUSjbw4catSIUo` — 2 sheets `Danh Sach Task` & `Tong Quan & Quy Tac`, gồm `14` sub-tasks `TASK-01.1` ➔ `TASK-04.3`, tổng `10.50` ngày công).
- **Nội dung chính đã ghi nhận:**
  1. Thiết kế phân tách vai trò `ProbationaryTeacher` (`User.LinkedStudentId -> Students.Id`), mở rộng Khối `Dự Bị` (`DU_BI`) & thuộc tính `ClassRoom.Session` (`Morning` / `Afternoon`).
  2. Chuẩn hóa Ma trận Khối & Ca học (4 lớp cố định `Dự Bị 1..4` ca Chiều; chặn Dự Bị dạy ca Chiều và chống IDOR).
  3. Chuẩn hóa 5 Cột mốc Đức tin & Tuyên hứa (`BaptismDate`, `FirstCommunionDate`, `ConfirmationDate`, `BaoDongPromiseDate`, `CatechistPromiseDate` kèm ràng buộc cứng `>= 18` tuổi để nâng cấp Role lên `Teacher`).
  4. Lộ trình tương thích ngược với hiện trạng source code (`User.StudentId`, `ClassRoom.Shift`, `StudentSacramentRecords`, `UserProfileViewModel`, `ClassesController`).
- **Danh sách tài liệu `AI-Knowledge` tạo mới / cập nhật:**
  - `AI-Knowledge/05-FEATURES/FEAT-P6-01-PROBATIONARY-TEACHER-AND-AFTERNOON-SESSION.md` (NEW FILE)
  - `AI-Knowledge/AI-KNOWLEDGE-STRUCTURE.md` (Modified — cập nhật cây thư mục `05-FEATURES/`)
  - `AI-Knowledge/00-OVERVIEW/CODING-RULES.md` (Modified — bổ sung mục 5 quy chuẩn đặt tên `{yyyyMMdd}_{TenBang_Hoac_ChucNang}.sql` và chạy trực tiếp trên pgAdmin cho PostgreSQL trong thư mục `script/`)
  - `gemini.md` (Modified — bổ sung quy tắc SQL script trong `script/` vào Mục 6, 7.1 và 8)
  - `AI-Knowledge/06-UPDATE-LOG/PENDING-UPDATES.md` (Modified — ghi nhận backlog 14 sub-tasks Phase 6 & danh sách tài liệu cần đồng bộ sau khi code)
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-LOG.md` (Modified)

---

### Phiên cập nhật: Nâng hạn AccessToken lên 8 ngày & Mặc định duy trì đăng nhập 14 ngày
- **Thời gian cập nhật:** `2026-11-16T13:20:00+07:00`
- **Mục tiêu:** Cập nhật `AccessTokenExpirationMinutes` lên `11520` phút (8 ngày) và mặc định chọn ô "Duy trì đăng nhập (14 ngày)" (`RememberMe = true`) trên trang đăng nhập.
- **Danh sách file source cập nhật:**
  - `ManagerStudentCaltholic/appsettings.json` (`AccessTokenExpirationMinutes`: `30` ➔ `11520`)
  - `ManagerStudentCaltholic/appsettings.Development.json` (`AccessTokenExpirationMinutes`: `30` ➔ `11520`)
  - `ManagerStudentCaltholic/Services/TokenService.cs` (fallback `11520` phút trong `GenerateAccessToken`)
  - `ManagerStudentCaltholic/Models/ViewModels/AuthViewModels.cs` (`LoginRequestDto.RememberMe = true`)
  - `ManagerStudentCaltholic/Controllers/AccountController.cs` (truyền `new LoginRequestDto { RememberMe = true, ReturnUrl = returnUrl }` ở `GET Login`, và dùng `AddDays(8)` khi `!RememberMe` ở `POST Login`)
- **Danh sách tài liệu `AI-Knowledge` đã cập nhật:**
  - `AI-Knowledge/00-OVERVIEW/TECH-STACK.md`
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-LOG.md`

---

### Phiên cập nhật: Sửa cảnh báo EF Core Production (Global Query Filters & SplitQuery)
- **Thời gian cập nhật:** `2026-11-16T13:12:00+07:00`
- **Mục tiêu:** Xử lý triệt để 2 nhóm cảnh báo `[WRN]` trong log Production:
  1. Cảnh báo `PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning` trên 14 thực thể con có khóa ngoại bắt buộc trỏ tới các thực thể đã có Global Query Filter (`Student`, `ClassRoom`, `Enrollment`, `MassCampaign`, `SacramentApprovalBatch`) và 2 thực thể phụ thuộc bắc cầu (`AttendanceAuditLog`, `ClassCurriculumVersion`).
  2. Cảnh báo `MultipleCollectionIncludeWarning` khi biên dịch truy vấn nạp nhiều collection navigation mà chưa cấu hình `QuerySplittingBehavior`.
- **Danh sách file source cập nhật:**
  - `ManagerStudentCaltholic/Data/ParishDbContext.cs` (bổ sung Matching Global Query Filter cho 16 thực thể con/bắc cầu)
  - `ManagerStudentCaltholic/Extensions/ServiceCollectionExtensions.cs` (bổ sung `UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)` trong `UseNpgsql`)
  - `ManagerStudentCaltholic/Controllers/ClassesController.cs` (`.AsSplitQuery()`)
  - `ManagerStudentCaltholic/Controllers/LookupController.cs` (`.AsSplitQuery()`)
  - `ManagerStudentCaltholic/Controllers/PrintReportsController.cs` (`.AsSplitQuery()`)
  - `ManagerStudentCaltholic/Services/ClassEvaluationService.cs` (`.AsSplitQuery()`)
  - `ManagerStudentCaltholic/Services/StaffStudentLookupService.cs` (`.AsSplitQuery()` tại 2 truy vấn đa tập hợp)
- **Danh sách tài liệu `AI-Knowledge` đã cập nhật:**
  - `AI-Knowledge/02-DATABASE/DATABASE-OVERVIEW.md`
  - `AI-Knowledge/00-OVERVIEW/CODING-RULES.md`
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-LOG.md`

---

### Phiên cập nhật: `c0e828a` ➔ `2a3263d` (+ Working Tree `2026-11-15`)
- **Thời gian cập nhật:** `2026-11-15T13:50:56+07:00`
- **Commit trước đó (`Baseline`):** `c0e828a` (`perf(mobile): optimize mobile layout rendering, remove scroll listener & prevent SW reload loop`)
- **Commit hiện tại (`HEAD`):** `2a3263d` (`add`) kèm thay đổi working tree tại `appsettings.json`, `appsettings.Development.json`, `docker-compose.yml`
- **Phạm vi mã nguồn thay đổi:** `53` tệp mã nguồn & cấu hình (`7 Added`, `46 Modified`, `0 Deleted`, `0 Renamed`, loại trừ `3` build artifacts; ghi nhận `2` tệp untracked `nginx/default.conf`, `script/seed-curriculum-data.sql`).
- **Các tính năng / Module được đồng bộ:**
  1. **Module `LessonPlans` (`FEAT-P5-07`):** Đồng bộ đầy đủ `IClassCurriculumService`, `ClassCurriculumService`, `ClassCurriculumDocument`, `ClassCurriculumVersion`, `ClassLessonPlan`, `CurriculumDtos`, `LessonPlanWorkspaceViewModel`, `LessonPlansController` (6 action mới) vào `ARCHITECTURE.md`, `TABLE-INDEX.json`, `TABLE-RELATIONSHIPS.md`, `DATABASE-OVERVIEW.md` và `03-CODE-INDEX/*.jsonl`. Ghi nhận `NEEDS_VERIFICATION` do `ManagerStudentCaltholic/Migrations/` hiện rỗng.
  2. **Module `Attendance` (`FEAT-P5-04`):** Đồng bộ `UndoScanCheckIn` / `UndoScanCheckInAsync` (5 giây), `UndoScanRequestDto`, tra cứu mã năm cũ `StudentCodeHistories` + alias cache O(1), `GetOfflineStudentsCache` (`HistoricalCodes`), `ParishOfflineEngine.undoOfflineQrScan` vào `ATTENDANCE.md`, `FAST-QR-CHECKIN-AND-OFFLINE-SYNC.md`, `ARCHITECTURE.md`, `PROJECT.md` và `03-CODE-INDEX/*.jsonl`.
  3. **Module `PublicRegistration`:** Bổ sung luồng `Resubmit`, `SubmitResubmit`, `ViewOwnCertificate`, `PublicRegistrationResubmitDto`, `Views/PublicRegistration/Resubmit.cshtml` vào `PROJECT.md` và `03-CODE-INDEX/*.jsonl`.
  4. **Module `UserAccount`, `Security`, `Cache`, `PWA`:** Đồng bộ cấu hình duy trì phiên Cookie & Refresh Token **14 ngày**, `PersistKeysToFileSystem` (`dataprotection-keys`), phân quyền `AccountController.Profile(long? id)` / `UpdateProfile`, Circuit Breaker 30s + `IMemoryCache` fallback trong `RedisCacheService`, sửa `PwaController.Offline` trả `Views/Pwa/Index.cshtml` (`/Offline` và `/icons/{fileName}`).
- **Danh sách tài liệu `AI-Knowledge` đã cập nhật trong đợt đồng bộ (`18` files):**
  - `AI-Knowledge/AI-KNOWLEDGE-STRUCTURE.md`
  - `AI-Knowledge/00-OVERVIEW/PROJECT.md`
  - `AI-Knowledge/00-OVERVIEW/ARCHITECTURE.md`
  - `AI-Knowledge/00-OVERVIEW/TECH-STACK.md`
  - `AI-Knowledge/01-MODULES/ATTENDANCE.md`
  - `AI-Knowledge/02-DATABASE/DATABASE-OVERVIEW.md`
  - `AI-Knowledge/02-DATABASE/TABLE-INDEX.json`
  - `AI-Knowledge/02-DATABASE/TABLE-RELATIONSHIPS.md`
  - `AI-Knowledge/03-CODE-INDEX/FILE-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/SYMBOL-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/ROUTE-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/DEPENDENCY-INDEX.jsonl`
  - `AI-Knowledge/04-INTEGRATIONS/INTEGRATION-OVERVIEW.md`
  - `AI-Knowledge/05-FEATURES/FAST-QR-CHECKIN-AND-OFFLINE-SYNC.md`
  - `AI-Knowledge/06-UPDATE-LOG/KNOWLEDGE-BASELINE.json`
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-LOG.md`
  - `AI-Knowledge/06-UPDATE-LOG/PENDING-UPDATES.md`
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-REPORT.md`
  *(Trước đó trong bước phân tích đã tạo/cập nhật `CHANGE-ANALYSIS.md`, `IMPACT-ANALYSIS.md`, `KNOWLEDGE-UPDATE-PLAN.md`, `AFFECTED-FILES.json`.)*
- **Điểm tồn đọng (`NEEDS_VERIFICATION`):** Xem chi tiết tại `PENDING-UPDATES.md` và `UPDATE-REPORT.md`.

---

### Phiên cập nhật: `FEAT-P5-04`
- **Thời gian cập nhật:** `2026-11-05T09:48:00+07:00`
- **Mã tính năng:** `FEAT-P5-04` (Điểm danh & QR - Nâng cấp giao diện Quét QR Điểm danh)
- **Sub-tasks:**
  - `TASK-P5-04.1`: Thiết kế lại Khung ngắm Camera (Viewfinder HUD) & Điều khiển Phần cứng (Flash Torch, Flip, Zoom slider, rung & âm báo).
  - `TASK-P5-04.2`: Thanh Chuyển đổi Nhanh Buổi Quét (Session Quick-Switcher) & Cảnh báo Thẻ Mã Năm Cũ (`StudentCodeHistories`).
  - `TASK-P5-04.3`: Khay Lịch sử Vừa Quét (Recent Scans Drawer) & Hoàn tác (Undo) 5 Giây (`/Attendance/UndoScanCheckIn` & `ParishOfflineEngine.undoOfflineQrScan`).
  - `TASK-P5-04.4`: Tối ưu Quét Liên tục (Continuous Scan, chống trùng 3s) & Đồng bộ Hàng đợi Offline.
- **Danh sách file source cập nhật:**
  - `ManagerStudentCaltholic/Views/Attendance/ScanQr.cshtml`
  - `ManagerStudentCaltholic/Controllers/AttendanceController.cs`
  - `ManagerStudentCaltholic/Services/RedisAttendanceService.cs`
  - `ManagerStudentCaltholic/Interface/Services/IRedisAttendanceService.cs`
  - `ManagerStudentCaltholic/Models/ViewModels/AttendanceViewModels.cs`
  - `ManagerStudentCaltholic/wwwroot/js/offline-attendance.js`
- **Danh sách tài liệu `AI-Knowledge` tạo mới:**
  - `AI-Knowledge/05-FEATURES/FEAT-P5-04-QR-SCANNER-UPGRADE.md`

### Phiên cập nhật: `7c61591` ➔ `c0e828a`
- **Thời gian cập nhật:** `2026-11-04T22:14:00+07:00`
- **Commit trước đó (`Baseline`):** `7c61591` (`feat: Implement attendance dispute submission and management...`)
- **Commit hiện tại (`HEAD`):** `c0e828a` (`perf(mobile): optimize mobile layout rendering, remove scroll listener & prevent SW reload loop`)
- **Tổng số file source thay đổi:** `19` files (`11 Added`, `8 Modified`, `0 Deleted`, `0 Renamed`).
- **Các tính năng / Module được cập nhật:**
  1. **`FEAT-P5-01` (Module `Common` / `StaffLookup`):** Cổng tra cứu 360 độ thiếu nhi nội bộ tại Trang chủ cho GLV/BĐH đã đăng nhập (`StaffStudentLookupService`, `IStaffStudentLookupService`, `LookupViewOption`, `StaffQuickLookupLog`, `StaffStudentLookupDtos`, `HomeController`, `_StaffStudentLookupWidget.cshtml`, `staff-student-lookup.js`).
  2. **`FEAT-P5-02` / `TASK-P5-02.1` (Module `Common` / Responsive UI):** Thiết kế khung giao diện Mobile-First với nhánh `@if (isMobile)` trong `_Layout.cshtml`, `HttpRequestExtensions.IsMobileDevice`, Header thu gọn `_LayoutMobileHeader.cshtml`, Thanh điều hướng đáy 5 phân khu `_LayoutMobileBottomNav.cshtml`, `mobile-layout.css`, và tối ưu vòng đời PWA trong `pwa-installer.js`.
- **Danh sách tài liệu `AI-Knowledge` đã cập nhật (Modified):**
  - `AI-Knowledge/00-OVERVIEW/PROJECT.md`
  - `AI-Knowledge/00-OVERVIEW/ARCHITECTURE.md`
  - `AI-Knowledge/00-OVERVIEW/TECH-STACK.md`
  - `AI-Knowledge/02-DATABASE/DATABASE-OVERVIEW.md`
  - `AI-Knowledge/02-DATABASE/TABLE-INDEX.json`
  - `AI-Knowledge/02-DATABASE/TABLE-RELATIONSHIPS.md`
  - `AI-Knowledge/03-CODE-INDEX/FILE-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/SYMBOL-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/ROUTE-INDEX.jsonl`
  - `AI-Knowledge/03-CODE-INDEX/DEPENDENCY-INDEX.jsonl`
  - `AI-Knowledge/06-UPDATE-LOG/KNOWLEDGE-BASELINE.json`
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-LOG.md`
  - `AI-Knowledge/06-UPDATE-LOG/PENDING-UPDATES.md`
- **Danh sách tài liệu `AI-Knowledge` tạo mới (NEW FILE):**
  - `AI-Knowledge/05-FEATURES/FEAT-P5-01-STAFF-QUICK-LOOKUP.md`
  - `AI-Knowledge/05-FEATURES/FEAT-P5-02-MOBILE-FIRST-UI.md`
  - `AI-Knowledge/06-UPDATE-LOG/UPDATE-REPORT.md` (đồng bộ với `UPDATE-REPORT.md` tại thư mục gốc)
- **Kết quả kiểm tra (Validation):** Hoàn tất đồng bộ 100% các thay đổi từ commit `7c61591` đến `c0e828a`.

---

### Cập nhật Ngày 05/11/2026 - FEAT-P5-07: Quản Lý Kế Hoạch Lớp Theo Version Ngày Sửa
- **Phân hệ:** `Học vụ & Giáo án` (`LessonPlans`)
- **Mã tính năng:** `FEAT-P5-07` (Sub-tasks: `TASK-P5-07.1`, `TASK-P5-07.2`, `TASK-P5-07.3`, `TASK-P5-07.4`)
- **Nội dung thực hiện:**
  1. **TASK-P5-07.1 (Database & Sync):**
     - Tạo Entity `ClassCurriculumDocument` (kế hoạch hiện hành, snapshot JSON `ContentJson`, thông tin file version mới nhất).
     - Tạo Entity `ClassCurriculumVersion` (lịch sử phiên bản ngày sửa, bản chụp tuần học, đường dẫn file `.xlsx` tự động sinh).
     - Cập nhật `ClassLessonPlan`: Bổ sung `CurriculumDocumentId`, `WeekNumber`, `Semester` và liên kết với `ClassCurriculumDocument`.
     - Cấu hình Fluent API trong `ParishDbContext` cho `ClassCurriculumDocument`, `ClassCurriculumVersion` và `ClassLessonPlan`. Đã được xác nhận áp dụng migration & DDL xuống PostgreSQL (`script/seed-curriculum-data.sql`; thư mục `ManagerStudentCaltholic/Migrations/` hiện để trống sau commit `cfb2b5e`).
  2. **TASK-P5-07.2 (Parser đa định dạng):**
     - Xây dựng dịch vụ đọc file đa định dạng trong `ClassCurriculumService`: hỗ trợ `.xlsx` (ClosedXML), `.docx` (OpenXML), `.csv` (StreamReader với auto delimiter detection), `.md` (Markdown Table & List), và `.pdf` (PdfPig).
     - Tự động chuẩn hóa số tuần, phát hiện ngày thi/nghỉ lễ, trả về DTOs nạp trực tiếp vào giao diện web mà không cần reload trang.
  3. **TASK-P5-07.3 (Biên tập trực tuyến & Tự động sinh file version):**
     - Trình biên tập bảng tuần tương tác: sửa tuần, ngày học, chủ đề, GLV, công tắc đánh dấu thi/nghỉ lễ, tính chuỗi Chúa Nhật tự động.
     - Tự động sinh file Excel `.xlsx` chuẩn mẫu Giáo xứ gắn hậu tố version và ngày sửa (`KeHoach_{Class}_v{Version}_{YYYYMMDD}.xlsx`), lưu an toàn vào `PrivateUploads/curriculums`.
     - Lưu phiên bản vào `ClassCurriculumVersions` và đồng bộ nguyên tử sang `ClassLessonPlans` qua `IExecutionStrategy`.
  4. **TASK-P5-07.4 (Giao diện tích hợp, Xem lịch sử & Rollback):**
     - Cập nhật `LessonPlansController` và View `Views/LessonPlans/Index.cshtml` với giao diện 3 Tab trực quan.
     - Hỗ trợ xem lại snapshot từng phiên bản cũ, tải file `.xlsx` của ngày sửa bất kỳ, và chức năng Khôi phục (Rollback) an toàn.


## [15/11/2026] - Khắc phục toàn bộ 9 Issues kiểm định độc lập (`ISS-AUD-001` ➔ `ISS-AUD-009`)
- **Phạm vi xử lý:** Khắc phục toàn bộ sai lệch giữa mã nguồn hiện hành (`2a3263d` + working tree), comment đồng bộ Write-Through, cấu trúc bảng CSDL và kho tri thức `AI-Knowledge/`.
- **Các nội dung đã cập nhật:**
  1. **`ISS-AUD-001` (`00-OVERVIEW/`):** Xóa bỏ hoàn toàn module/domain giả lập (`Booking`, `Payment`, `Hotel`). Cập nhật `MODULE-INVENTORY.json` (`8` module thực tế), `PROJECT-INVENTORY.json` (`200` tệp) và `SOURCE-INVENTORY.md` (`200` tệp, đủ `28` Controllers).
  2. **`ISS-AUD-002` (`DATABASE-OVERVIEW.md`, `UPDATE-LOG.md`, `PENDING-UPDATES.md`):** Xác nhận trạng thái migrations/DDL PostgreSQL đã được Developer chạy và kiểm chứng (`verified`); làm rõ mô hình `43 DbSet<T>`, DDL tại `script/seed-curriculum-data.sql` và trạng thái thư mục `Migrations/` sau commit `cfb2b5e`.
  3. **`ISS-AUD-003` (`TABLE-INDEX.json`, `TABLE-RELATIONSHIPS.md`):** Đồng bộ tự động từ `ParishDbContext.cs` và `Models/Entities/*.cs` đủ **`43/43` bảng** (`Diff = 0`).
  4. **`ISS-AUD-004` & `ISS-AUD-009` (`03-CODE-INDEX/*.jsonl`, `PROJECT-DEPENDENCY-DIAGRAM.md`):** Đóng block Mermaid `PROJECT-DEPENDENCY-DIAGRAM.md`; mở rộng `FILE-INDEX.jsonl` lên `114` tệp (đủ `28/28` Controllers); tái đồng bộ `SYMBOL-INDEX.jsonl` (`192` symbols), `ROUTE-INDEX.jsonl` (`52` routes) và `DEPENDENCY-INDEX.jsonl` (`66` edges) với `0` giá trị `null` và `0` tham chiếu mồ côi.
  5. **`ISS-AUD-005` (`01-MODULES/ATTENDANCE.md`, `ARCHITECTURE.md`, `Request Flow Diagram.md`, `INTEGRATION-OVERVIEW.md` & XML/code comments):** Cập nhật thống nhất cơ chế ghi **Write-Through trực tiếp** xuống PostgreSQL cho cả `ScanCheckIn` và `SaveBatch` (`P2-LOG-16 FIX`) kèm Hangfire job dự phòng 10 phút; chỉnh lại dependency QR mã cũ dùng trực tiếp `StudentCodeHistories`.
  6. **`ISS-AUD-006`, `ISS-AUD-007`, `ISS-AUD-008` (`05-FEATURES/`):** Sửa `#staffStudentQuickSearchInput`, `280ms`, `term.length > 0`, `OriginalCode/ArchivedYearCode/NewCode`, `IsHistoricalMatch/MatchedHistoricalCode`, `LookupViewOptions`, cooldown QR `3s (3000ms)`, Mobile UI `56px` / `#mobileMenuOffcanvas` / `z-index 1070`, và `{versionId:long}` trong `FEAT-P5-07`.
