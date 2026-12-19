# KẾ HOẠCH CẬP NHẬT KHO TRI THỨC AI (KNOWLEDGE UPDATE PLAN)

- **Dự án:** `ManagerStudentCaltholic`
- **Baseline hiện tại (`KNOWLEDGE-BASELINE.json`):**
  - `lastFeatureSync`: `Fix-Sec-Inf (PR #99) + OAuth2 Drive (37a30f3)` (`lastFeatureSyncCommit = 37a30f3`, commit `6e2b975`)
  - `lastIndexedCommit`: `2a3263d` *(vẫn cần quét bổ sung khoảng trung gian `2a3263d..37a30f3` khi cập nhật `03-CODE-INDEX/`)*
- **Phiên bản mục tiêu phân tích (`HEAD` trên `main`):** `00c6049` (`fix button close inapp banner`)
- **Quy tắc bước phân tích:** **KHÔNG cập nhật các tài liệu Knowledge chính ở bước này**; tài liệu này chỉ lập kế hoạch cập nhật chính xác cho đợt đồng bộ kế tiếp.

---

## 1. Danh sách Tài liệu `AI-Knowledge/` Cần Tạo Mới / Cập nhật

| STT | Đường dẫn tài liệu | Phân loại | Ưu tiên | Nội dung cần cập nhật (đã xác minh từ source) |
|---|---|---|---|---|
| 1 | `AI-Knowledge/05-FEATURES/FEAT-EVT-POPUP-INAPP-BANNER.md` | **Create** | High | Lập đặc tả đầy đủ cho `FEAT-EVT-POPUP`: mục tiêu, `InAppPopup` (`PriorityLevel`, `TargetAudience`, `DismissPolicy`, `BgScheduleMode`), `InAppPopupBackgroundSchedule` (`SEASONAL`/`WEEKLY`), luồng `HomeController.ActivePopup`, `PopupAdminController`, `PopupBannerCacheService` (local-first disk cache + Hangfire jobs `00:00`/`02:00`), `CloudMediaController` (`/media/{id}`, `[AllowAnonymous]` cho `BANNER_BG`), `_InAppPopupModal.cshtml` & `popup-banner.js`. |
| 2 | `AI-Knowledge/05-FEATURES/FEAT-P6-02-ATTENDANCE-SCORE-COLUMN-AND-REVIEW.md` | **Verify / Update** | High | Tệp đã được tạo ở `3079269`; cần đối chiếu lại với `HEAD` (`00c6049`) sau khi gộp `PR #102`, `PR #103` (`80c1961`, `facf4ed`) để đảm bảo khớp tên action, DTOs, `AttendanceHybridFormulaEngine`, `RedisAttendanceReviewService`, và `AttendanceScoreReviewTests`. |
| 3 | `AI-Knowledge/05-FEATURES/FEAT-P5-08-GOOGLE-DRIVE-STORAGE-AND-LOG-BACKJOB.md` | **Update** | High | Bổ sung `IRestoredDriveLogService` / `RestoredDriveLogService` + `RestoredLogCleanupBackgroundService` (TTL 10 phút tại `PrivateUploads/restored_logs`), `LogsController.RestoreDriveLog` / `DeleteRestoredLog`, `SystemMetricsCollector` (RAM/Disk metrics), 3 method mới của `IGoogleDriveStorageService`, và `GoogleDriveStorageServiceTests`. |
| 4 | `AI-Knowledge/05-FEATURES/FEAT-P5-02-MOBILE-FIRST-UI.md` | **Update** | Medium | Bổ sung liên kết `AttendanceScoreReview` & `PopupAdmin` trong `_LayoutMobileHeader.cshtml` và ghi nhận việc tách CSS sidebar Desktop sang `desktop-sidebar.css` bên nhánh `else` của `_Layout.cshtml`. |
| 5 | `AI-Knowledge/02-DATABASE/DATABASE-OVERVIEW.md` & `TABLE-INDEX.json` & `TABLE-RELATIONSHIPS.md` | **Update** | High | Bổ sung 2 bảng mới `InAppPopups` & `InAppPopupBackgroundSchedules` (cùng `ContentHtml` nullable và `PriorityLevel`), đối chiếu lại `AttendanceGradingConfigs` & `AttendanceScoreAuditLogs` & unique partial indexes của `GradeConfigurations`, và tham chiếu các SQL scripts `20261208_*`, `20261218_*`, `20261219_*`. |
| 6 | `AI-Knowledge/00-OVERVIEW/PROJECT.md` & `ARCHITECTURE.md` | **Update** | High | Bổ sung phân hệ `FEAT-EVT-POPUP`, `FEAT-P6-02`, 2 Hangfire recurring jobs (`00:00`, `02:00`), `RestoredLogCleanupBackgroundService`, `CacheKeys.ActivePopupConfig`, và cấu trúc Desktop Sidebar (`desktop-sidebar.css`). |
| 7 | `AI-Knowledge/00-OVERVIEW/SOURCE-INVENTORY.md` & `PROJECT-INVENTORY.json` & `MODULE-INVENTORY.json` | **Update** | Medium | Bổ sung 31 tệp mới (Controllers, Services, Interfaces, Entities, DTOs, ViewModels, Views, JS/CSS, 4 SQL scripts, 2 test files) và cập nhật `README.md`. |
| 8 | `AI-Knowledge/04-INTEGRATIONS/INTEGRATION-OVERVIEW.md` & `EXTERNAL-APIS.md` | **Update** | Medium | Cập nhật 3 method Google Drive API mới (`CheckFileExistsOnDriveAsync`, `EnsureLocalFileSyncedToDriveAsync`, `DeleteFileOnDriveOnlyAsync`), Redis key `system:active_popup_config` và Redis prefix cho `RedisAttendanceReviewService`, cùng 2 Hangfire jobs mới. |
| 9 | `AI-Knowledge/AI-KNOWLEDGE-STRUCTURE.md` | **Update** | Low | Bổ sung `FEAT-EVT-POPUP-INAPP-BANNER.md` vào cây thư mục minh họa tại `05-FEATURES/`. |
| 10 | `AI-Knowledge/03-CODE-INDEX/FILE-INDEX.jsonl` | **Update** | High | Bổ sung 31 tệp mới từ `6e2b975..00c6049` và bắt kịp phần tồn đọng từ `2a3263d..37a30f3`. |
| 11 | `AI-Knowledge/03-CODE-INDEX/SYMBOL-INDEX.jsonl` | **Update** | High | Bổ sung symbols mới: `PopupAdminController`, `InAppPopup*`, `PopupBannerCacheService`, `AttendanceScoreReview*`, `AttendanceHybridFormulaEngine`, `RedisAttendanceReviewService`, `RestoredDriveLogService`, `RestoredLogCleanupBackgroundService`, `SystemMetricsCollector` methods, `GradeCalculationService` overloads, `GoogleDriveStorageService` methods. |
| 12 | `AI-Knowledge/03-CODE-INDEX/ROUTE-INDEX.jsonl` | **Update** | High | Bổ sung các routes của `PopupAdminController` (`/Admin/Popups/*`), `GradesController` (`AttendanceScoreReview` + 9 API actions), `LogsController` (`RestoreDriveLog`, `DeleteRestoredLog`), `HomeController` (`/Home/ActivePopup`, `/Home/Privacy`), và `CloudMediaController` (`/media/{id:long}`). |
| 13 | `AI-Knowledge/03-CODE-INDEX/DEPENDENCY-INDEX.jsonl` | **Update** | High | Bổ sung cạnh `INJECTS` / `CALLS` cho `FEAT-P6-02`, `FEAT-EVT-POPUP`, `RestoredDriveLogService`, `_Layout.cshtml`, `_LayoutMobileHeader.cshtml`. |
| 14 | `AI-Knowledge/06-UPDATE-LOG/KNOWLEDGE-BASELINE.json`, `UPDATE-LOG.md`, `PENDING-UPDATES.md` | **Update** | Final | Chỉ cập nhật sau khi hoàn tất đồng bộ và kiểm định cú pháp JSON/JSONL; nâng `lastFeatureSyncCommit` lên `00c6049` (và `lastIndexedCommit` nếu đã quét đủ `03-CODE-INDEX/`). |

---

## 2. Lộ trình Thực thi Đề xuất (Step-by-Step Roadmap)

1. **Giai đoạn 1 — Đồng bộ Database & Feature Docs (`02-DATABASE/`, `05-FEATURES/`):**
   - Tạo `FEAT-EVT-POPUP-INAPP-BANNER.md`.
   - Rà soát `FEAT-P6-02-ATTENDANCE-SCORE-COLUMN-AND-REVIEW.md`, cập nhật `FEAT-P5-08-GOOGLE-DRIVE-STORAGE-AND-LOG-BACKJOB.md` và `FEAT-P5-02-MOBILE-FIRST-UI.md`.
   - Cập nhật `DATABASE-OVERVIEW.md`, `TABLE-INDEX.json`, `TABLE-RELATIONSHIPS.md` cho `InAppPopups` & `InAppPopupBackgroundSchedules`.
2. **Giai đoạn 2 — Cập nhật Kiến trúc, Tổng quan & Tích hợp (`00-OVERVIEW/`, `04-INTEGRATIONS/`):**
   - Cập nhật `PROJECT.md`, `ARCHITECTURE.md`, `SOURCE-INVENTORY.md`, `PROJECT-INVENTORY.json`, `MODULE-INVENTORY.json`, `INTEGRATION-OVERVIEW.md`, `EXTERNAL-APIS.md`, `AI-KNOWLEDGE-STRUCTURE.md`.
3. **Giai đoạn 3 — Tái quét & Cập nhật Chỉ mục Máy đọc (`03-CODE-INDEX/*.jsonl`):**
   - Đồng bộ toàn bộ 31 tệp mới và 28 tệp sửa từ `6e2b975..00c6049` cùng phần tồn đọng `2a3263d..37a30f3`.
4. **Giai đoạn 4 — Kiểm định & Chốt Baseline (`06-UPDATE-LOG/`):**
   - Kiểm tra hợp lệ toàn bộ `.json` và `.jsonl`, đối chiếu `NEEDS_VERIFICATION`, sau đó cập nhật `KNOWLEDGE-BASELINE.json`, `UPDATE-LOG.md`, `PENDING-UPDATES.md`.
