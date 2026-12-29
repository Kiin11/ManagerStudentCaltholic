# FEATURE SPECIFICATION: CẤU HÌNH MẪU CHẤM ĐIỂM CHUYÊN CẦN & QUY ƯỚC 2026–2027 (`FEAT-ATT-SAMPLE`)

> **Trạng thái:** `COMPLETED (4/4 Sub-tasks: TASK-ATT-08 → TASK-ATT-11)`  
> **Phân hệ:** Học vụ & Sổ điểm (`Grades` / `Attendance`)  
> **Nền tảng hỗ trợ:** Web App (Desktop) & Web Mobile (Mobile-First — kế thừa `@if (isMobile)`)  
> **Bảng Database mới:** `AttendanceFormulaConfigs` (`PARISH_SAMPLE` / `CLASS_CUSTOM`), `StudentAttendanceScoreDetails` (chi tiết điểm thành phần theo `StudentId`)  
> **SQL Script pgAdmin:** `script/20261222_AttendanceFormulaConfigs_SamplePreset.sql`, `script/20261222_StudentAttendanceScoreDetails.sql`

---

## 1. Mục tiêu Nghiệp vụ

1. Cho phép **Admin / Ban Điều Hành (`ExecutiveBoard`)** thiết lập bộ công thức chấm điểm chuyên cần mẫu chuẩn cho toàn Giáo xứ (`ScopeType = PARISH_SAMPLE`, `ClassId = NULL`) theo `(AcademicYearId, Semester)` kèm file **PDF quy định gốc** lưu trên Google Drive (`CloudMediaFiles`, danh mục `ATTENDANCE_RULE_PDF`).
2. Khi **Giáo lý viên Chủ nhiệm (`Teacher` + `ClassTeachers.RoleInClass = 'HEAD'`)** mở **Bước 2** màn hình Xem xét điểm chuyên cần (`/Grades/AttendanceScoreReview`), hệ thống tự động kế thừa mẫu chuẩn Giáo xứ; Chủ nhiệm có thể tùy chỉnh riêng cho lớp mình (`CLASS_CUSTOM`), xem PDF quy định mẫu qua proxy `/media/{id}`, hoặc bấm **Khôi phục mẫu chuẩn**.
3. **Quy ước tính điểm chuyên cần 2026–2027 (`FormulaMode = PARISH_STANDARD`):**
   - **3 cột phụ** được tính & hiển thị ngay trong `AttendanceScoreReview` (Bước 2, 4, 5, Redis Draft/Dry-run và `GradeRecords.Note` / `AttendanceScoreAuditLogs.BreakdownSummary`), **giữ nguyên 1 cột duy nhất `ATTENDANCE` trên `GradeConfigurations` và `/Grades/Index`**:
     1. **CC Đi học Giáo lý hàng tuần:** Có phép (buổi 1–2: `10.0`, buổi 3–6: `-0.75/buổi`, buổi 7: `6.0`, buổi 8: `5.0`, buổi 9: `4.0` + cảnh báo Trưởng khối/PCM); Không phép hỗ trợ cả mức thường (`8.0 / 6.0 / 4.0`) lẫn **nhắc và có xin đúng hạn** (`9.0 / 7.0 / 5.0`) qua toggle theo từng thiếu nhi tại Bước 4.
     2. **CC Tham dự Thánh lễ Chúa nhật:** Quy đổi `2 buổi không xếp hàng = 1 buổi xếp hàng`, bảng điểm `≥12 → 10 ... 1–3 → 1, 0 → 0`; tự động miễn cho **Tiền Khai Tâm, Khai Tâm 1A, Khai Tâm 1B**; hỗ trợ tùy chọn `excludeBeforeDate` (bỏ qua các tuần đầu tháng 9).
     3. **Điểm cộng Lễ Thứ 5:** `+0.25đ/buổi`, tối đa `+2.50đ` (10 buổi), mốc quà lưu niệm `≥ 11 buổi`.
   - **Công thức tổng hợp:**
     - `TB = IncludeSundayMass ? (CC Đi học + CC Đi lễ CN) / 2 : CC Đi học`
     - `Điểm Chuyên cần = Clamp(Round(TB + Cộng Lễ Thứ 5), 0.0, 10.0)` *(điểm dư > 10 không cộng dồn HK sau).*

---

## 2. Thành phần Code Chính

- **Entity & DB:** `Models/Entities/AttendanceFormulaConfig.cs`, `Data/ParishDbContext.cs` (`UX_AttendanceFormulaConfigs_ParishSample`, `UX_AttendanceFormulaConfigs_ClassCustom`), `Models/Entities/CloudMediaFile.cs` (`CloudMediaCategory.AttendanceRulePdf`).
- **Media Proxy:** `Controllers/CloudMediaController.cs` (cho phép staff xem `ATTENDANCE_RULE_PDF` inline với `Cache-Control: private, max-age=3600`).
- **Rule Engine & DTOs:** `Services/AttendanceHybridFormulaEngine.cs`, `Models/DTOs/AttendanceScoreReviewDtos.cs`.
- **Service & DI:** `Interface/Services/IAttendanceFormulaConfigService.cs`, `Services/AttendanceFormulaConfigService.cs`, `Services/AttendanceScoreReviewService.cs`, `Extensions/ServiceCollectionExtensions.cs`.
- **Controller Endpoints (`GradesController.cs`):**
  - `GET /Grades/GetParishAttendanceSample?semester=1`
  - `POST /Grades/SaveParishAttendanceSample` (`[Authorize(Roles = "Admin,ExecutiveBoard")]`, multipart PDF ≤ 15MB + magic bytes `%PDF-`)
  - `POST /Grades/SaveClassCustomFormula` (`[Authorize(Roles = "Teacher")]`, kiểm tra `HEAD` + `!IsGradeLocked`)
  - `POST /Grades/ResetClassFormulaToSample` (`[Authorize(Roles = "Teacher")]`, kiểm tra `HEAD` + `!IsGradeLocked`)
- **UI (Desktop & Mobile):** `Views/Grades/AttendanceScoreReview.cshtml`, `wwwroot/js/attendance-score-review.js`.
- **Unit Tests:** `tests/ManagerStudentCaltholic.Tests/AttendanceFormulaSampleTests.cs`.
