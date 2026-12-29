# DANH SÁCH CHỈNH SỬA ĐỀ XUẤT SAU KIỂM ĐỊNH (REQUIRED CORRECTIONS)

- **Thời gian kiểm định:** `2026-12-19T09:22:28+07:00`
- **Lưu ý:** Theo quy tắc kiểm định độc lập, các hạng mục dưới đây **chỉ ghi nhận để xử lý ở đợt bảo trì kế tiếp**, không tự ý sửa tài liệu trong bước audit.

---

## 1. Hạng mục Cần Khắc phục (Code Index & Inventory)

| ID | Mức độ | Tệp đích | Hành động đề xuất |
|---|---|---|---|
| `ISS-AUD-20261219-01` | **MEDIUM** | `AI-Knowledge/03-CODE-INDEX/FILE-INDEX.jsonl` | Chuẩn hóa tiền tố đường dẫn `ManagerStudentCaltholic/` cho `133` dòng cũ từ mốc `2a3263d` để thống nhất hoàn toàn với `31` dòng mới và `tests/`. |
| `ISS-AUD-20261219-02` | **MEDIUM** | `AI-Knowledge/03-CODE-INDEX/FILE-INDEX.jsonl` | Bổ sung `39` tệp C# lõi còn thiếu từ khoảng `2a3263d..37a30f3` (`AttendanceWriteBehindBackgroundService.cs`, `ProfileHistoryService.cs`, `IProfileHistoryService.cs`, và `36` Entities như `GradeLevel.cs`, `User.cs`, `Student.cs`...) để nâng `lastIndexedCommit` lên `00c6049`. |
| `ISS-AUD-20261219-03` | **LOW** | `AI-Knowledge/00-OVERVIEW/SOURCE-INVENTORY.md` | Rà soát và dọn các dòng lỗi thời (`Views/Error.cshtml.cs`, `Views/Privacy.cshtml.cs`, `docker-compose.yml`, `nginx/default.conf`) nếu không còn cần lưu vết lịch sử. |
| `ISS-AUD-20261219-04` | **LOW** | `AI-Knowledge/00-OVERVIEW/MODULE-INVENTORY.json` | Cập nhật mô tả hoặc bổ sung phạm vi `PopupAdmin` (`FEAT-EVT-POPUP`) và `AttendanceScoreReview` (`FEAT-P6-02`). |

## 2. Hạng mục Cần Xác minh Thủ công (`NEEDS_VERIFICATION`)

- `ISS-AUD-20261219-05`:
  1. Xác nhận đã chạy đủ 4 SQL scripts trên pgAdmin PostgreSQL đích (`20261208_GradeConfigurations_AttendanceScoreColumn_Semester.sql`, `20261218_InAppPopups_BackgroundSchedules_FeatEvtPopup.sql`, `20261219_InAppPopups_ContentHtml_Nullable.sql`, `20261219_InAppPopups_PriorityLevel.sql`).
  2. Bổ sung bộ test cho `InAppPopupService`, `PopupBannerCacheService`, `PopupAdminController`, `CloudMediaController` (`BANNER_BG`) và `RestoredDriveLogService`.
