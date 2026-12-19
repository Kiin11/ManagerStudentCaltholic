# BÁO CÁO KIỂM ĐỊNH CHẤT LƯỢNG AI-KNOWLEDGE (KNOWLEDGE VALIDATION REPORT)

- **Dự án:** `ManagerStudentCaltholic`
- **Thời gian kiểm định:** `2026-12-19T09:22:28+07:00`
- **Vai trò:** Independent Codebase Knowledge Auditor
- **Phạm vi đối chiếu:** Toàn bộ `AI-Knowledge/` sau đợt đồng bộ `6e2b975..00c6049` (theo [UPDATE-REPORT.md](file:///d:/github/ManagerStudentCaltholic/AI-Knowledge/06-UPDATE-LOG/UPDATE-REPORT.md)) so với source code thực tế tại `HEAD` (`00c6049`).

---

## 1. Kết luận Tổng thể

### **Trạng thái kiểm định: `PASS WITH WARNINGS` (`0` lỗi cú pháp JSON/JSONL, `0` đường dẫn chết trong `FILE-INDEX.jsonl`, khớp `48/48` bảng giữa `ParishDbContext` và `TABLE-INDEX.json`; còn `4` vấn đề cấu trúc/phạm vi và `3` hạng mục `NEEDS_VERIFICATION`)**

---

## 2. Kết quả Kiểm tra 10 Hạng mục Độc lập

| STT | Hạng mục kiểm tra | Kết quả | Bằng chứng kiểm chứng |
|---|---|---|---|
| 1 | **Class, method, namespace & file path** | **PASS (với cảnh báo định dạng)** | Tất cả `25` symbol mới trong `SYMBOL-INDEX.jsonl` và `31` file mới trong `FILE-INDEX.jsonl` khớp đúng namespace/class/file thực tế (`PopupAdminController`, `InAppPopup*`, `PopupBannerCacheService`, `AttendanceScoreReview*`, `RestoredDriveLogService`, `GoogleDriveStorageService`, `SystemMetricsCollector`). Tuy nhiên phát hiện `133` dòng cũ trong `FILE-INDEX.jsonl` thiếu tiền tố `ManagerStudentCaltholic/` và `39` tệp C# lõi (2 Services, 1 Interface, 36 Entities) từ mốc `2a3263d..37a30f3` chưa nằm trong `FILE-INDEX.jsonl`. |
| 2 | **Route & Controller Action** | **PASS** | `26` route mới trong `ROUTE-INDEX.jsonl` (`/Admin/Popups/*`, `/Home/ActivePopup`, `/Home/Privacy`, `/media/{id:long}`, `/Admin/Logs/RestoreDriveLog`, `/Admin/Logs/DeleteRestoredLog`, `/Grades/AttendanceScoreReview` + 9 API actions) khớp chính xác attribute và action trong `PopupAdminController`, `HomeController`, `CloudMediaController`, `LogsController`, `GradesController`. |
| 3 | **Dependency có bằng chứng** | **PASS** | `12` cạnh `INJECTS` / `CALLS` mới trong `DEPENDENCY-INDEX.jsonl` đều có bằng chứng trực tiếp qua constructor injection hoặc lời gọi phương thức trong source code. |
| 4 | **Feature docs mô tả đúng luồng xử lý** | **PASS** | `FEAT-EVT-POPUP-INAPP-BANNER.md`, `FEAT-P6-02-ATTENDANCE-SCORE-COLUMN-AND-REVIEW.md`, `FEAT-P5-08-...md` và `FEAT-P5-02-...md` mô tả đúng luồng thực tế trong `InAppPopupService`, `PopupBannerCacheService`, `CloudMediaController`, `AttendanceScoreReviewService`, `_Layout.cshtml`. |
| 5 | **Database table, column & relationship** | **PASS** | `ParishDbContext.cs` có đúng `48` thuộc tính `public DbSet<...>`; `TABLE-INDEX.json` có đúng `48` bảng; `DATABASE-OVERVIEW.md` và `TABLE-RELATIONSHIPS.md` phản ánh đầy đủ `AttendanceGradingConfigs`, `AttendanceScoreAuditLogs`, `InAppPopups`, `InAppPopupBackgroundSchedules`. |
| 6 | **API & Integration** | **PASS** | `INTEGRATION-OVERVIEW.md` và `EXTERNAL-APIS.md` phản ánh đúng 2 Hangfire RecurringJobs mới (`00:00`, `02:00` UTC+7), `RestoredLogCleanupBackgroundService`, `CacheKeys.ActivePopupConfig` (`system:active_popup_config`), và 3 method Google Drive mới (`CheckFileExistsOnDriveAsync`, `EnsureLocalFileSyncedToDriveAsync`, `DeleteFileOnDriveOnlyAsync`). |
| 7 | **Tham chiếu tới class/method/file đã xóa** | **PASS (với cảnh báo tồn đọng)** | Không có class/method nào bị xóa trong `6e2b975..00c6049`; `SOURCE-INVENTORY.md` vẫn giữ ghi chú lịch sử cho `docker-compose.yml`, `nginx/default.conf` (đã tách sang `parish-infra-config`) và `Views/Error.cshtml.cs`, `Views/Privacy.cshtml.cs`. |
| 8 | **Tính hợp lệ JSON / JSONL** | **PASS** | Kiểm tra tự động toàn bộ `.json` (`4` tệp) và `.jsonl` (`4` tệp) trong `AI-Knowledge/`: **`0` lỗi cú pháp**. |
| 9 | **Tài liệu bị ảnh hưởng nhưng chưa cập nhật** | **WARNING** | `00-OVERVIEW/MODULE-INVENTORY.json` chưa bổ sung module/phạm vi `PopupAdmin` (hoặc cập nhật mô tả `AcademicAndGradesModule` / `GovernanceAndSystemModule`); `03-CODE-INDEX/` vẫn còn khoảng chênh `2a3263d..37a30f3` (`39` tệp C# lõi chưa vào `FILE-INDEX.jsonl`). |
| 10 | **Đánh dấu thông tin suy luận / `NEEDS_VERIFICATION`** | **PASS** | `IMPACT-ANALYSIS.md`, `DATABASE-OVERVIEW.md`, `PENDING-UPDATES.md` và `UPDATE-REPORT.md` đều phân biệt rõ `[Xác nhận được]` / `[Suy luận kiến trúc]` và liệt kê rõ các hạng mục `NEEDS_VERIFICATION`. |
