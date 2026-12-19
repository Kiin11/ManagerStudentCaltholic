# BÁO CÁO CẬP NHẬT AI-KNOWLEDGE (UPDATE REPORT)

- **Dự án:** `ManagerStudentCaltholic`
- **Thời gian hoàn tất:** `2026-12-19T09:22:15+07:00`
- **Phạm vi đồng bộ:** `6e2b975` (`37a30f3` baseline) ➔ `00c6049` (`HEAD` trên `main`)

---

## 1. Danh sách File Knowledge Đã Cập nhật (`17` tệp)
1. `AI-Knowledge/00-OVERVIEW/PROJECT.md`
2. `AI-Knowledge/00-OVERVIEW/ARCHITECTURE.md`
3. `AI-Knowledge/00-OVERVIEW/SOURCE-INVENTORY.md`
4. `AI-Knowledge/00-OVERVIEW/PROJECT-INVENTORY.json`
5. `AI-Knowledge/02-DATABASE/DATABASE-OVERVIEW.md`
6. `AI-Knowledge/02-DATABASE/TABLE-INDEX.json`
7. `AI-Knowledge/02-DATABASE/TABLE-RELATIONSHIPS.md`
8. `AI-Knowledge/03-CODE-INDEX/FILE-INDEX.jsonl` (`+31` entries)
9. `AI-Knowledge/03-CODE-INDEX/SYMBOL-INDEX.jsonl` (`+25` entries)
10. `AI-Knowledge/03-CODE-INDEX/ROUTE-INDEX.jsonl` (`+26` entries)
11. `AI-Knowledge/03-CODE-INDEX/DEPENDENCY-INDEX.jsonl` (`+12` entries)
12. `AI-Knowledge/04-INTEGRATIONS/INTEGRATION-OVERVIEW.md`
13. `AI-Knowledge/04-INTEGRATIONS/EXTERNAL-APIS.md`
14. `AI-Knowledge/05-FEATURES/FEAT-P5-02-MOBILE-FIRST-UI.md`
15. `AI-Knowledge/05-FEATURES/FEAT-P5-08-GOOGLE-DRIVE-STORAGE-AND-LOG-BACKJOB.md`
16. `AI-Knowledge/AI-KNOWLEDGE-STRUCTURE.md`
17. `AI-Knowledge/06-UPDATE-LOG/` (`CHANGE-ANALYSIS.md`, `IMPACT-ANALYSIS.md`, `KNOWLEDGE-UPDATE-PLAN.md`, `AFFECTED-FILES.json`, `KNOWLEDGE-BASELINE.json`, `UPDATE-LOG.md`, `PENDING-UPDATES.md`)

## 2. Danh sách File Knowledge Mới (`1` tệp)
- **NEW FILE:** `AI-Knowledge/05-FEATURES/FEAT-EVT-POPUP-INAPP-BANNER.md`

## 3. Danh sách File Knowledge Đã Xóa (`0` tệp)
- Không có tệp nào bị xóa.

## 4. Các Module và Feature Bị Ảnh hưởng
- **Module `Grades` & `FEAT-P6-02`:** Bắt buộc cột & điểm `ATTENDANCE` khi tính ĐTB HK ở `GradesController.Index`, bổ sung 9 actions `AttendanceScoreReview`, `AttendanceHybridFormulaEngine`, `RedisAttendanceReviewService` (TTL 12h), `AttendanceGradingConfigs`, `AttendanceScoreAuditLogs`.
- **Feature mới `FEAT-EVT-POPUP` & `CloudMedia`:** Bổ sung `InAppPopups`, `InAppPopupBackgroundSchedules`, `PopupAdminController` (`/Admin/Popups/*`), `InAppPopupService`, `PopupBannerCacheService`, `HomeController.ActivePopup`, mở `[AllowAnonymous]` cho `CloudMediaController.File` riêng `BANNER_BG` với route `/media/{id:long}`, 2 Hangfire RecurringJobs (`00:00`, `02:00` UTC+7).
- **Module `Admin Logs` (`FEAT-P5-08`):** Bổ sung `RestoredDriveLogService`, `RestoredLogCleanupBackgroundService`, `LogsController.RestoreDriveLog`/`DeleteRestoredLog`, RAM/Disk telemetry trong `SystemMetricsCollector`, và `GoogleDriveStorageServiceTests`.
- **Giao diện Desktop & Navigation (`FEAT-P5-02` / `_Layout`):** Tái thiết kế `#app-sidebar` (`desktop-sidebar.css`), nhúng `_InAppPopupModal` & `popup-banner.js`, bổ sung `ACD_ATTENDANCE_SCORE_REVIEW` trong `FeatureNavigationService`.
- **Module `Home`:** Bổ sung `HomeController.Privacy` & `Views/Home/Privacy.cshtml`.

## 5. Các Dependency Thay đổi
- `GradesController` ➔ `INJECTS` `IAttendanceScoreReviewService`
- `AttendanceScoreReviewService` ➔ `INJECTS` `IRedisAttendanceReviewService`, `IGradeCalculationService` & `CALLS` `AttendanceHybridFormulaEngine`
- `HomeController` ➔ `INJECTS` `IInAppPopupService`
- `CloudMediaController` ➔ `INJECTS` `IPopupBannerCacheService`
- `PopupAdminController` ➔ `INJECTS` `IInAppPopupService`, `IPopupBannerCacheService`
- `PopupBannerCacheService` ➔ `INJECTS` `IGoogleDriveStorageService`
- `InAppPopupService` ➔ `INJECTS` `ICacheService`
- `LogsController` & `RestoredLogCleanupBackgroundService` ➔ `INJECTS` `IRestoredDriveLogService`

## 6. Những Điểm Chưa Xác minh (`NEEDS_VERIFICATION`) & Cần Kiểm tra Thủ công
1. **Thực thi SQL Scripts trên PostgreSQL đích:** Xác nhận 4 script trong `script/` (`20261208_*`, `20261218_*`, `20261219_*`) đã được chạy trên pgAdmin của môi trường target (vì `Migrations/` trống).
2. **Khoảng chênh `03-CODE-INDEX/` từ `2a3263d..37a30f3`:** `lastIndexedCommit` vẫn giữ `2a3263d`; cần một đợt quét rà soát phần symbol/route trung gian trước đây.
3. **Kiểm thử tự động:** Chưa có test tự động cho `FEAT-EVT-POPUP` và `RestoredDriveLogService`.
4. **Hạ tầng ngoài repo (`parish-infra-config`):** Vẫn giữ theo dõi `SEC-INF-01..04` trong `PENDING-UPDATES.md`.
