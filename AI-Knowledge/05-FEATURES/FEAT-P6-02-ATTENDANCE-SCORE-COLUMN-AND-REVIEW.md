# FEATURE SPECIFICATION: XEM XÉT, GỢI Ý & CHỐT ĐIỂM CHUYÊN CẦN VÀO BẢNG ĐIỂM HỌC KỲ (`FEAT-P6-02`)

> **Trạng thái:** `COMPLETED (7/7 Sub-tasks + Khóa nhập trực tiếp cột Chuyên cần + Trạng thái Xếp hàng Lễ CN — 0 Warning(s), 0 Error(s) — 49/49 xUnit Tests Pass)`  
> **Phân hệ:** Học vụ & Sổ điểm (`Grades` / `Attendance`)  
> **Nền tảng hỗ trợ:** Web App (Desktop) & Web Mobile (Mobile-First — kế thừa nhánh `@if (isMobile)` của `FEAT-P5-02`)  
> **Quy mô:** `7 Sub-tasks` (`TASK-ATT-01` ➔ `TASK-ATT-07`)  
> **Module liên quan:** `Grades`, `Attendance`, `Security`, `Cache` (`parish_redis`)  
> **Bảng Database liên quan:** `GradeConfigurations`, `GradeRecords`, `ClassTeachers`, `Classes`, `AcademicYears`, `Enrollments`, `Attendances`, `StudentCodeHistories`, `FeaturePermissionRules`, và 2 bảng mới thiết kế: `AttendanceGradingConfigs`, `AttendanceScoreAuditLogs`  
> **SQL Script pgAdmin đi kèm:** `script/20261208_GradeConfigurations_AttendanceScoreColumn_Semester.sql`

---

## 1. Thông tin chung & Mục tiêu Nghiệp vụ

Cung cấp công cụ **5 bước trực quan** trên cả **Web App (Desktop)** và **Web Mobile (Mobile-First)** giúp **Giáo lý viên Chủ nhiệm** tổng hợp dữ liệu chuyên cần theo học kỳ (chuẩn múi giờ `UTC+7` / `Asia/Ho_Chi_Minh`, bao gồm cả thiếu nhi chuyển lớp giữa kỳ), tùy chỉnh công thức cộng/trừ **kết hợp đa điều kiện** (đơn giá từng buổi kết hợp điều kiện **Bằng `=`**, **Trong khoảng `X–Y`**, **Lớn hơn `>`**, **Nhỏ hơn `<`**), hỗ trợ cả **Chế độ Chấm thật (lưu nháp bền vững)** lẫn **Chế độ Dry-run trên Redis (`dryrun:score:{academic_year_id}:{semester}:{class_id}:{user_id}:{student_id}`, TTL 12h)** để xem trước **Điểm chuyên cần** và **Điểm Trung bình Học kỳ (ĐTB HK) tạm thời**, lọc nhanh danh sách thiếu nhi chưa có điểm chuyên cần, xem xét gợi ý điểm cho từng em (đảm bảo không bao giờ `< 0.0`) và **chốt lưu hàng loạt vào Sổ điểm (PostgreSQL)** làm điều kiện bắt buộc để tính **Điểm Trung bình Học kỳ (ĐTB HK)**.

---

## 2. Đối chiếu Hiện trạng Source Code & Chiến lược Tương thích ngược

Trước khi lập trình các sub-task `TASK-ATT-01` ➔ `TASK-ATT-07`, cần ánh xạ chính xác các khái niệm trong đặc tả nghiệp vụ sang cấu trúc thực tế đã xác minh từ mã nguồn (`Single Source of Truth`):

| Khái niệm trong Đặc tả | Hiện trạng Source Code Đã Kiểm Chứng (`Verified Current State`) | Thiết kế Ánh xạ & Chiến lược Tương thích ngược (`FEAT-P6-02`) |
|---|---|---|
| **Cột điểm & Sổ điểm chính thức** | Toàn bộ hệ thống hiện hành (`GradesController`, `LookupController`, `ParentMessagesController`, `PrintReportsController`, `ClassEvaluationService`, `ProfileHistoryService`, `PromotionEvaluationService`, `SacramentEvaluationService`) sử dụng cặp bảng **`GradeConfigurations`** + **`GradeRecords`** (khóa ngoại `EnrollmentId`, `GradeConfigurationId`). Cặp `grade_columns` / `student_grades` là schema cũ ít caller (`GradePermissionService.GetEffectiveColumnsAsync`). | Cột điểm Chuyên cần được khởi tạo trên **`GradeConfigurations`** với mã loại chuẩn **`ScoreType = "ATTENDANCE"`**, `DisplayName = "Chuyên cần"`, `WeightFactor = 1` (hoặc `2`, `3`), `IsRequired = true`, `IsSacramentExam = false`. Cập nhật `GradesController.DeleteCustomColumn` để **chặn xóa** cột có `ScoreType == "ATTENDANCE"`. |
| **Vai trò "Chủ nhiệm" (`GLV_TRUONG` / `IsHomeroom`)** | Bảng **`ClassTeachers`** (`ClassTeacher.cs:30`, `ParishDbContext.cs:199`) dùng cột **`RoleInClass`** (`VARCHAR(20)`) với 3 giá trị thực tế: **`"HEAD"`** (GLV Chủ nhiệm — xem `ClassesController.cs:423`, `AttendanceController.cs:1177`, `ProfileHistoryService.cs:146`), `"MEMBER"` (GLV Đồng hành / GLV phụ), và `"DEPUTY"` (GLV Dự bị / Trợ tá). Hiện **không có** cột `Position` hay `IsHomeroom`. | Ánh xạ trực tiếp `GLV_TRUONG` (đặc tả) $\equiv$ `ClassTeachers.RoleInClass == "HEAD"`. Policy phân quyền `TASK-ATT-01` kiểm tra đồng thời `User.Role == UserRole.Teacher` **VÀ** tồn tại bản ghi `ClassTeachers` có `UserId == currentUserId && ClassRoomId == classId && AcademicYearId == currentYear.Id && RoleInClass == "HEAD"`. Chặn cứng `MEMBER`, `DEPUTY`, `ProbationaryTeacher`, `Parent` và chặn IDOR chéo lớp. |
| **Khóa Sổ Điểm** | Bảng **`Classes`** (`ClassRoom.cs`) đã có cột **`IsGradeLocked`** (`BOOLEAN`, mặc định `false`) kiểm tra tại `GradesController.cs:366, 524, 623`. | Tái sử dụng trực tiếp `ClassRoom.IsGradeLocked`. Khi `IsGradeLocked == true`, chặn mọi ghi thật vào `GradeRecords`/`GradeConfigurations`, nhưng vẫn cho phép Chủ nhiệm (`HEAD`) và `Admin` chạy **Dry-run trên Redis**. |
| **Trạng thái Điểm danh (`Attendances`)** | `AttendanceTimeHelper.cs:5-12` định nghĩa `AttendanceStatus`: `LINED_UP`, `PRESENT`, `LATE`, `ABSENT_PERMITTED`, `ABSENT_UNPERMITTED`. Bảng `Attendances` lưu `DayOfWeek` (`0 = Sunday`, `4 = Thursday`), `AttendedMass`, `MassStatus`, `ClassAttended`, `ClassStatus`. | Ánh xạ trạng thái trong Formula Engine: riêng **Đi lễ Chúa Nhật** tách đầy đủ 5 trạng thái (`LINED_UP` — Xếp hàng, `PRESENT` — Có mặt, `LATE` — Đi trễ, `ABSENT_EXCUSED` $\leftrightarrow$ `ABSENT_PERMITTED`, `ABSENT_UNEXCUSED` $\leftrightarrow$ `ABSENT_UNPERMITTED`); Học Giáo lý CN gồm 4 trạng thái (`PRESENT`, `LATE`, `ABSENT_EXCUSED`, `ABSENT_UNEXCUSED`); Đi lễ Thứ 5 gồm `PRESENT` / `ABSENT`. |
| **Múi giờ Việt Nam (`UTC+7`)** | `Program.cs:19` bật `Npgsql.EnableLegacyTimestampBehavior = true`. `VietnamTimeHelper.cs` đã chuẩn hóa múi giờ `Asia/Ho_Chi_Minh` (`UTC+7`) và hàm `NormalizeBusinessDateUtcKind(date)`. | Dùng `VietnamTimeHelper` chuẩn hóa biên ngày `[FromDate, ToDate]` theo giờ Việt Nam (`00:00:00` ➔ `23:59:59.999 UTC+7`, quy đổi tương ứng sang `UTC` khi lọc các trường `TIMESTAMP WITH TIME ZONE` / `CreatedAt` và lọc chính xác `AttendanceDate` theo ngày nghiệp vụ Việt Nam) để không bỏ sót lượt quét QR Thánh Lễ sáng sớm trước `07:00`. |
| **Lưu vết Kiểm toán (Audit Log)** | Codebase hiện chỉ có `AttendanceAuditLogs` (FK bắt buộc tới `AttendanceId`) và chưa có bảng `AuditLogs` chung (`MassCampaignService` từng comment bỏ `AuditLogs`). | Bổ sung bảng **`AttendanceScoreAuditLogs`** chuyên biệt lưu vết chốt điểm Chuyên cần (kèm `OldScore`, `SuggestedScore`, `FinalScore`, `IsManualOverride`, `ManualNote`, `FormulaSnapshotJson`, `UpdatedByUserId`, `IpAddress`, `CreatedAt`) và `AttendanceGradingConfigs` lưu khung thời gian + công thức mặc định của lớp/học kỳ. |
| **Tính ĐTB Học kỳ (`GradeCalculationService`)** | `GradeCalculationService.CalculateSemesterAverage` (`GradeCalculationService.cs:27-53`) hiện bỏ qua các cột có điểm `null` và vẫn trả về ĐTB nếu còn ít nhất 1 cột khác có điểm. | Cập nhật quy tắc (Patch #7): Nếu học kỳ **chưa có cột `ScoreType == "ATTENDANCE"`** hoặc điểm cột `ATTENDANCE` của học sinh đang **`NULL`** $\rightarrow$ trả về `null` (không tính ĐTB HK, không tự coi `NULL` là `0.0`). Khi `GradesController.SaveSingleCell` sửa điểm thành phần khác, tự động đọc lại cột `ATTENDANCE` đã lưu trong `GradeRecords` để tính lại ĐTB HK tức thì. |
| **Redis Cache (`parish_redis`, giới hạn `96mb`)** | `GradesController.Index` cache `GradeConfigurations` bằng `CacheKeys.GradeConfigsByClass(yearId, gradeLevel, classId)` (TTL `3 giờ`, prefix `ParishQLGL:` qua `IDistributedCache`). Điểm danh QR dùng `IConnectionMultiplexer` với prefix `ATT:*`. | `IRedisAttendanceReviewService` sử dụng trực tiếp `IConnectionMultiplexer` (`IDatabase`) với 2 namespace cô lập `dryrun:*` và `draft:attendance_score:*` (**TTL cứng `12 giờ` / `43.200s`**), quét bằng `SCAN` (tuyệt đối không dùng `KEYS *`). Khi khởi tạo cột Chuyên cần mới (qua UI hoặc SQL script), cần gọi `_cacheService.InvalidateGradeConfigsCacheAsync(...)` để làm mới cache bảng điểm. |

---

## 3. Phân quyền Truy cập, Điều kiện Tiên quyết & Kiến trúc Lưu trữ Redis

### 3.1. Quy tắc Phân quyền & Định nghĩa Vai trò Chủ nhiệm (Patch #3)
* **Định nghĩa chính xác vai trò "Chủ nhiệm" trên Database:**
  * Trên bảng `Users` và `ClassTeachers`, vai trò **Chủ nhiệm** (`GLV_TRUONG` trong đặc tả nghiệp vụ) được xác định **duy nhất** bởi tài khoản có `Users.Role = 'Teacher'` **VÀ** có bản ghi phân công tại lớp đó trong niên khóa hiện hành với **`ClassTeachers.RoleInClass = 'HEAD'`**.
  * **Chặn cứng các vai trò khác:** `MEMBER` (GLV Đồng hành / GLV phụ), `DEPUTY` (GLV Dự bị / Trợ tá), `ProbationaryTeacher` (Dự bị dạy Ca Sáng), `BranchHead` (nếu không trực tiếp là `Teacher` giữ `HEAD` của lớp đó) và `Parent` **tuyệt đối không thấy menu điều hướng và bị chặn ở Backend (`403 Forbidden`)** — không được phép chỉnh khung thời gian học kỳ hay chốt lưu điểm thật.
  * Áp dụng đồng thời `StaffSelfActionGuard` chống tự thao tác điểm cho hồ sơ `LinkedStudentId` của chính tài khoản đó (nếu có).
* **Đối tượng được phép truy cập trang:** **Chỉ Giáo lý viên Chủ nhiệm (`RoleInClass = 'HEAD'` của lớp) và Quản trị viên (`Admin`)**.
* **Giới hạn phạm vi theo lớp chủ nhiệm (Strict Class Isolation):**
  * Khi **Chủ nhiệm** mở giao diện, hệ thống tự động lọc và **chỉ tải danh sách các lớp mà tài khoản đó giữ chức vụ `HEAD`** trong niên khóa hiện hành (`AcademicYear.IsCurrent == true`).
  * Chủ nhiệm của lớp nào chỉ xem, chạy Dry-run và chốt điểm được cho học sinh thuộc lớp đó; **tuyệt đối không thể xem hoặc thao tác dữ liệu của lớp khác** (kiểm tra chặt ở Backend chống IDOR khi đổi `classId` hoặc `studentId`).
* **Kiểm tra trạng thái Khóa Sổ Điểm (`Classes.IsGradeLocked`):**
  * Nếu Ban Điều Hành đã bật **Khóa Sổ Điểm** cho lớp (`IsGradeLocked = true`), hệ thống chặn hoàn toàn thao tác ghi điểm chuyên cần thật vào PostgreSQL (nhưng vẫn cho phép Chủ nhiệm và Admin chạy **Dry-run trên Redis** để mô phỏng/đối chiếu số liệu).
* **Ma trận quyền hạn giữa Chủ nhiệm (`HEAD`) và `Admin`:**

| Chức năng / Thao tác | Giáo lý viên Chủ nhiệm (`Teacher` + `RoleInClass = HEAD`) | Quản trị viên (`Admin`) |
| :--- | :---: | :---: |
| Thấy menu trên Taskbar & Nút tại Bảng điểm (`/Grades`) | **Có** | **Có** |
| Khởi tạo cột & Hệ số Chuyên cần thật vào DB (nếu chưa có) | **Có** (Khi ở chế độ Chấm thật & sổ chưa khóa) | **Không** (Chỉ chọn **Hệ số giả định** cho Dry-run) |
| Xem thống kê chuyên cần & Thử nghiệm công thức | **Có** (Chỉ lớp mình làm `HEAD`) | **Có** (Chế độ Dry-run kiểm thử toàn hệ thống) |
| Tùy chỉnh & Lưu khung thời gian học kỳ (`From - To`) | **Có** | **Không** (Chỉ chỉnh tạm trong Dry-run, không lưu DB) |
| Lưu cấu hình công thức mặc định cho lớp | **Có** | **Không** |
| **Chạy Dry-run trên Redis (TTL 12h)** | **Có** (Tùy chọn bật/tắt linh hoạt) | **Có** (Bắt buộc chỉ chạy Dry-run) |
| **Chốt Lưu thật từ Bước 5 vào Sổ điểm (PostgreSQL)** | **Có** (Khi sổ chưa khóa) | **Không** (Ẩn/chặn nút Lưu thật vào DB) |
| **Kết thúc Dry-run (Xóa key Redis & Không lưu vào DB)** | **Có** | **Có** |

### 3.2. Điều kiện Tiên quyết (Pre-check): Hệ số Cột điểm Chuyên cần & Hệ số Giả định (Patch #2)
* **Nguyên tắc:** Hệ số của cột điểm **Chuyên cần** (`GradeConfigurations.WeightFactor`: `1`, `2` hoặc `3`) **bắt buộc phải được xác định trước khi vào màn hình 5 bước** để đảm bảo tính chính xác của **ĐTB Học kỳ**.
* **Luồng kiểm tra tự động (Gatekeeper Flow):**
  1. **Trường hợp 1 — Lớp/Học kỳ đã có cột điểm Chuyên cần (`ScoreType = 'ATTENDANCE'`) trong PostgreSQL:**
     * Hệ thống **bỏ qua hoàn toàn** hộp thoại chọn hệ số, điều hướng thẳng vào giao diện 5 bước và tự động kế thừa hệ số đã cấu hình sẵn (hiển thị dạng nhãn chỉ đọc trên thanh thông tin lớp, VD: `Cột: Chuyên cần (Hệ số 1)`).
  2. **Trường hợp 2 — Lớp/Học kỳ chưa có cột điểm Chuyên cần (Chủ nhiệm ở Chế độ Chấm thật & Sổ chưa khóa):**
     * Ngay khi mở từ **Taskbar** hoặc **Bảng điểm (`/Grades`)**, hệ thống bật **Hộp thoại thiết lập tiên quyết (Pre-setup Modal / Bottom Sheet)**:
       * Yêu cầu Chủ nhiệm chọn **Hệ số cột điểm Chuyên cần** (`Hệ số 1`, `Hệ số 2`, `Hệ số 3`) áp dụng cho bảng điểm học kỳ.
       * Sau khi nhấn **"Xác nhận & Tiếp tục"**, hệ thống khởi tạo cột điểm **Chuyên cần** (`ScoreType = 'ATTENDANCE'`, `IsRequired = true`) với hệ số đã chọn vào bảng `GradeConfigurations`, làm mới Redis cache `GradeConfigsByClass`, và chuyển sang màn hình 5 bước. Từ các lần sau, hệ thống nhận diện đã có sẵn nên **không hỏi lại**.
  3. **Trường hợp 3 — Lớp chưa có cột điểm Chuyên cần nhưng đang ở Chế độ Dry-run (`Admin`, Chủ nhiệm vào thẳng Dry-run, hoặc `IsGradeLocked == true`):**
     * Hệ thống **không ghi cột mới vào PostgreSQL**; thay vào đó hiển thị hộp thoại chọn **Hệ số giả định (Assumed Weight)** (mặc định gợi ý `1`, cho phép đổi `1 / 2 / 3`) để tính toán **ĐTB Học kỳ tạm thời** trong phiên Dry-run.
     * Giá trị `assumedAttendanceWeight` được lưu kèm trong `dryrun:meta:...` trên Redis (TTL 12h). Nếu sau đó Chủ nhiệm chuyển sang **"Chốt & Lưu thật"** (khi sổ chưa khóa), hệ thống tự động dùng chính hệ số giả định này để khởi tạo cột `ATTENDANCE` thật vào `GradeConfigurations` trong cùng transaction.

### 3.3. Hai luồng mở giao diện (Entry Points)
1. **Mở từ Taskbar / Thanh điều hướng chính (Sidebar Desktop / Bottom Nav Mobile — `FeatureCode = ACD_ATTENDANCE_SCORE_REVIEW`, phân khu `ACADEMIC`):**
   * Hệ thống mặc định chọn lớp đầu tiên mà người dùng giữ chức vụ `HEAD` (nếu chủ nhiệm nhiều lớp thì cho phép chuyển đổi trong danh sách lớp của chính họ) và học kỳ hiện hành $\rightarrow$ Chạy **Pre-check Hệ số** $\rightarrow$ Vào màn hình 5 bước (`/Grades/AttendanceScoreReview`).
2. **Mở trực tiếp từ Bảng điểm (`/Grades/Index`):**
   * Tại thanh công cụ Sổ điểm của lớp, hiển thị nút **"Xem xét điểm chuyên cần"** (chỉ hiện với `Teacher` giữ `HEAD` của lớp đó và `Admin`).
   * Khi nhấn vào, hệ thống truyền ngữ cảnh (`academicYearId`, `semester`, `classId`) $\rightarrow$ Chạy **Pre-check Hệ số** $\rightarrow$ Vào màn hình 5 bước.

### 3.4. Kiến trúc Lưu trữ Đệm trên Redis (Patch #1 & Patch #5 — Đa ngữ cảnh, TTL 12h & Cô lập Đồng bộ)
* **Mục đích:** Toàn bộ dữ liệu chạy thử (**Dry-run**) và hàng đợi nháp trung gian từ Bước 4 sang Bước 5 (**Draft** của chế độ Chấm thật) được lưu trên **Redis (`parish_redis`)** với định danh đầy đủ theo niên khóa, học kỳ, lớp và người thao tác — giúp chống đè dữ liệu giữa các học kỳ/người dùng và bảo toàn danh sách Bước 5 khi F5/rớt mạng.
* **Quy ước Khóa Redis Chuẩn Hóa (Scoped Key Naming Convention):**
  * **Namespace Dry-run (Chạy thử nghiệm — Chủ nhiệm & Admin):**
    ```text
    dryrun:score:{academic_year_id}:{semester}:{class_id}:{user_id}:{student_id}
    dryrun:meta:{academic_year_id}:{semester}:{class_id}:{user_id}
    ```
    *(Ví dụ: `dryrun:score:2026:HK1:12:45:1045` — cô lập tuyệt đối giữa HK1 và HK2, giữa các niên khóa và từng người dùng)*
  * **Namespace Draft (Hàng đợi nháp Bước 4 $\rightarrow$ Bước 5 của Chế độ Chấm thật — Chỉ Chủ nhiệm):**
    ```text
    draft:attendance_score:{academic_year_id}:{semester}:{class_id}:{user_id}:{student_id}
    ```
* **Cấu trúc JSON Value lưu tại `dryrun:score:...` (và tương đương cho `draft:attendance_score:...`):**
  ```json
  {
    "academicYearId": 2026,
    "semester": "HK1",
    "classId": 12,
    "userId": 45,
    "studentId": 1045,
    "enrollmentId": 5021,
    "studentCode": "TN261045",
    "fullName": "Giuse Nguyễn Văn An",
    "attendanceColumnWeight": 1,
    "isAssumedWeight": false,
    "suggestedScore": 9.2,
    "finalDryRunScore": 9.2,
    "isManualOverride": false,
    "manualNote": null,
    "breakdown": "Điểm gốc: 8.0 | Lễ T5: +0.8 | Học CN: +0.5 | Lễ CN: -0.1 => Gợi ý: 9.2/10",
    "tempSemesterAverage": 8.15,
    "tempRank": "Giỏi",
    "updatedAtUtc": "2026-12-08T09:00:00Z"
  }
  ```
* **Quy tắc Vòng đời, TTL 12h & Cô lập Thuật toán Đồng bộ:**
  1. **TTL cứng = 12 giờ (`43.200` giây):** Tất cả các key thuộc `dryrun:*` và `draft:attendance_score:*` **bắt buộc thiết lập `TimeSpan.FromHours(12)` (`EX 43200`)** khi ghi vào Redis để bảo vệ giới hạn bộ nhớ `96mb` của `parish_redis`.
  2. **Cô lập tuyệt đối khỏi Thuật toán Đồng bộ (Sync Isolation Rule):**
     * Mọi thuật toán đồng bộ chính thức (`IRedisAttendanceService`, `AttendanceWriteBehindBackgroundService`, Hangfire job `syncback-redis-attendance-to-db`, đồng bộ QR Offline IndexedDB, Sổ điểm `/Grades`, cổng `/TraCuu`, xuất báo cáo/in ấn) **TUYỆT ĐỐI KHÔNG đọc hoặc quét dữ liệu từ `dryrun:*` hay `draft:attendance_score:*`**.
     * Các key này chỉ được truy xuất duy nhất bởi `IRedisAttendanceReviewService` cho đúng `(academic_year_id, semester, class_id, user_id)` đang thao tác.
  3. **Khôi phục phiên làm việc khi F5 / Đổi thiết bị:** Khi mở lại màn hình trong vòng 12 giờ, giao diện tự động nạp các key `dryrun:score:...` (chế độ Dry-run) hoặc `draft:attendance_score:...` (chế độ Chấm thật) vào **khung Bước 5**.
  4. **Khi bấm `Chốt & Lưu thật vào Sổ điểm` (Chủ nhiệm):** Validate toàn bộ bản ghi $\rightarrow$ Khởi tạo cột `ATTENDANCE` nếu đang dùng hệ số giả định $\rightarrow$ Ghi vào `GradeRecords` + `AttendanceScoreAuditLogs` trong 1 transaction (`CreateExecutionStrategy`) $\rightarrow$ Làm mới cache `GradeConfigsByClass` $\rightarrow$ Tính lại **ĐTB Học kỳ** thật $\rightarrow$ **Quét bằng `SCAN` + `DEL` xóa sạch toàn bộ key `dryrun:score:...`, `dryrun:meta:...` và `draft:attendance_score:...` của phiên trên Redis**.
  5. **Khi bấm `Kết thúc Dry-run (Không lưu)` (Chủ nhiệm & Admin):** Dùng `SCAN` (không dùng `KEYS`) + `DEL` xóa sạch `dryrun:score:{year}:{sem}:{class}:{user}:*` và `dryrun:meta:{year}:{sem}:{class}:{user}` mà **không tác động đến PostgreSQL**.

---

## 4. Luồng Nghiệp vụ 5 Bước & Sơ đồ Kiến trúc

### 4.1. Sơ đồ Luồng Xử lý End-to-End (Mermaid)

```mermaid
flowchart TD
    Entry["Entry Point:<br/>Taskbar (ACD_ATTENDANCE_SCORE_REVIEW)<br/>hoặc Nút tại /Grades/Index"] --> Auth{"TASK-ATT-01 Auth Guard:<br/>Admin HOẶC Teacher có<br/>ClassTeachers.RoleInClass = HEAD?"}
    Auth -- "Không" --> Deny["403 Forbidden (Chặn GLV phụ,<br/>Dự bị, Trợ tá, chéo lớp)"]
    Auth -- "Có" --> PreCheck{"TASK-ATT-02 Pre-check:<br/>GradeConfigurations đã có<br/>ScoreType = ATTENDANCE?"}

    PreCheck -- "Đã có" --> Step1["Bước 1: Chốt Khung thời gian From - To (UTC+7)<br/>Kế thừa Hệ số sẵn có (chỉ đọc)"]
    PreCheck -- "Chưa có + Chấm thật<br/>(HEAD & Sổ chưa khóa)" --> ModalReal["Modal / Bottom Sheet:<br/>Chọn Hệ số thật (1 / 2 / 3)<br/>Tạo cột vào GradeConfigurations"]
    ModalReal --> Step1
    PreCheck -- "Chưa có + Dry-run<br/>(Admin / Dry-run / Sổ khóa)" --> ModalDry["Modal / Bottom Sheet:<br/>Chọn Hệ số giả định (1 / 2 / 3)<br/>Lưu dryrun:meta trên Redis (TTL 12h)"]
    ModalDry --> Step1

    Step1 --> Step2["Bước 2: Cấu hình Công thức Kết hợp (Hybrid)<br/>Loại 1: Theo từng buổi + Loại 2: Điều kiện =, X-Y, >, <<br/>Chế độ khớp: BEST_SINGLE_MATCH | Làm tròn 1 chữ số | Kẹp [0.0, 10.0]"]
    Step2 --> Step3["Bước 3: Tìm kiếm Tên/Mã (hiện tại & mã cũ)<br/>Lọc mặc định 'Chưa có điểm chuyên cần'<br/>Thống kê Lễ T5 / Học CN / Lễ CN xuyên lớp theo (StudentId, AcademicYearId)"]
    Step3 --> Step4["Bước 4: Hiển thị Điểm gợi ý (>= 0.0) & ĐTB HK tạm thời<br/>Cho phép Sửa tay + Ghi chú ngoại lệ<br/>Lưu vào Redis draft:* hoặc dryrun:score:* (TTL 12h)"]
    Step4 --> Step5["Bước 5: Danh sách tổng hợp (đọc bền vững từ Redis)<br/>Rà soát / Sửa lại / Xóa khỏi danh sách"]

    Step5 -- "Chủ nhiệm: Lưu vào Sổ điểm /<br/>Chốt & Lưu thật (Sổ chưa khóa)" --> CommitDB["Transaction PostgreSQL:<br/>1. Tạo cột ATTENDANCE (nếu dùng hệ số giả định)<br/>2. Upsert GradeRecords + Ghi AttendanceScoreAuditLogs<br/>3. Invalidate Cache & Tính lại ĐTB HK<br/>4. SCAN + DEL key Redis của phiên"]
    Step5 -- "Chủ nhiệm / Admin:<br/>Kết thúc Dry-run (Không lưu)" --> ClearDry["SCAN + DEL dryrun:score:* & dryrun:meta:*<br/>Không ghi PostgreSQL"]
```

### 4.2. Chi tiết 5 Bước Vận hành

#### Bước 1: Chốt & Tùy chỉnh khung thời gian chấm điểm (Chuẩn hóa UTC+7 — Patch #6)
* Chọn Niên khóa và Học kỳ (`Học kì 1` / `Học kì 2`), kèm nhãn chỉ đọc hiển thị **Hệ số cột Chuyên cần** đã xác định ở Pre-check.
* Nếu học kỳ chưa có khung ngày `FromDate`–`ToDate` trong `AttendanceGradingConfigs`, giao diện mở bộ chọn ngày `Từ ngày (From)` – `Đến ngày (To)` và nút **"Lưu khung thời gian"** (chỉ Chủ nhiệm `HEAD` lưu được xuống PostgreSQL; khi ở Dry-run chỉ lưu tạm vào `dryrun:meta:...` trên Redis TTL 12h).
* **Quy tắc Chuẩn hóa Múi giờ Việt Nam (`Asia/Ho_Chi_Minh` — UTC+7):**
  * Mốc bắt đầu: `FromDate 00:00:00 (UTC+7)` $\rightarrow$ `FromDate - 1 ngày 17:00:00 UTC`.
  * Mốc kết thúc: `ToDate 23:59:59.999 (UTC+7)` $\rightarrow$ `ToDate 16:59:59.999 UTC`.
  * Đối với cột `Attendances.AttendanceDate` (lưu business date Việt Nam qua `VietnamTimeHelper.NormalizeBusinessDateUtcKind`), lọc theo `[NormalizeBusinessDateUtcKind(FromDate), NormalizeBusinessDateUtcKind(ToDate)]`, đảm bảo không bao giờ bỏ sót lượt quét QR Thánh Lễ sáng sớm trước `07:00`.

#### Bước 2: Chọn & Cấu hình công thức tính điểm Kết hợp (Chống Chồng Chéo & Làm Tròn — Patch #4)
* **3 tiêu chí kích hoạt độc lập:** (1) **Đi lễ Thứ 5**, (2) **Đi học Giáo lý Chúa Nhật**, (3) **Đi lễ Chúa Nhật**, cùng **Điểm gốc mặc định** (VD: `10.0` hoặc `8.0`) và **Chặn biên bắt buộc `[0.0, 10.0]`**.
* **Kết hợp 2 Loại Quy tắc trong cùng 1 tiêu chí (`HYBRID`):**
  * **Loại 1 — Đơn giá từng buổi (`PER_SESSION`):** $\text{Điểm}_{\text{Loại 1}} = \text{Số buổi} \times (\pm z)$.
  * **Loại 2 — Điều kiện số buổi (`CONDITIONAL_RULES` — `+ Thêm điều kiện`):** Hỗ trợ đủ 4 toán tử **`=` (`EQUALS`)**, **Trong khoảng `X–Y` (`BETWEEN`)**, **Lớn hơn `>` (`GREATER_THAN`)**, **Nhỏ hơn `<` (`LESS_THAN`)**.
* **Quy tắc Chống Chồng Chéo, Cảnh báo Mốc `0` & Làm Tròn Điểm:**
  1. `matchMode` cho Loại 2:
     * **`BEST_SINGLE_MATCH` (Mặc định khuyến nghị):** Chỉ lấy 1 mức điểm thỏa mãn có trị tuyệt đối lớn nhất / có lợi nhất, tránh cộng dồn ngoài ý muốn giữa nhiều điều kiện chồng nhau (VD: vừa `> 3` vừa `> 5`).
     * **`FIRST_MATCH`:** Khớp theo thứ tự từ trên xuống; chặn lưu nếu phát hiện 2 khoảng giao nhau trên cùng trạng thái.
     * **`SUM_ALL_MATCHED`:** Cộng dồn toàn bộ điều kiện thỏa mãn khi GLV chủ động chọn.
  2. **Cảnh báo mốc `0` với toán tử `<`:** Khi tạo điều kiện `< K` ($K \ge 1$), UI hiển thị nhãn cảnh báo màu vàng nhắc rằng `< K` bao gồm cả `0` buổi; nếu muốn loại trừ `0` buổi thì dùng khoảng `1 - (K - 1)`.
  3. **Làm tròn & Bảo vệ Biên điểm (`Score >= 0.0`):** Giữ số thực trong các phép cộng/trừ thành phần, chỉ làm tròn ở kết quả cuối cùng về **1 chữ số thập phân** (`Math.Round(rawScore, 1, MidpointRounding.AwayFromZero)`) theo chuẩn lưới Sổ điểm (hoặc 2 chữ số nếu bật tùy chọn thang `0.25`):
     $$\text{Điểm gợi ý} = \min\Big(10.0,\; \max\big(0.0,\; \text{Round}(\text{Điểm gốc} + \sum \Delta \text{Điểm}_{\text{Loại 1}} + \sum \Delta \text{Điểm}_{\text{Loại 2}})\big)\Big)$$
     Cả ô nhập **Sửa tay**, Redis payload và API Backend đều chặn cứng giá trị `< 0.0` hoặc `> 10.0`.

#### Bước 3: Tìm kiếm, Lọc học sinh (Chưa có điểm) & Thống kê Xuyên Lớp (Patch #6)
* Bộ chọn Lớp chỉ hiển thị các lớp người dùng giữ chức vụ `HEAD` (hoặc toàn hệ thống nếu `Admin` ở Dry-run).
* Ô tìm kiếm nhanh theo **Họ tên thiếu nhi** (có dấu/không dấu) hoặc **Mã thiếu nhi** (`Students.StudentCode` và mã cũ trong `StudentCodeHistories`).
* Toggle **"Chỉ hiện học sinh chưa có điểm chuyên cần"** (mặc định `Checked`): lọc các em thuộc `Enrollments` lớp hiện tại chưa có `GradeRecords.Score` ở cột `ATTENDANCE` **VÀ** chưa nằm trong hàng đợi Bước 5 trên Redis (`draft:...` / `dryrun:...`), kèm bộ đếm tiến độ (VD: `Còn 18/32 em chưa có điểm chuyên cần`).
* **Thống kê Chuyên cần Xuyên Lớp (Chuyển lớp giữa kỳ):** Danh sách học sinh lấy theo `Enrollments` hiện tại tại `classId`, nhưng khi đếm buổi **Lễ Thứ 5**, **Học Giáo lý CN**, **Lễ CN** trong `[FromDate, ToDate]`, truy vấn lọc qua tất cả `Enrollments` của **`(StudentId, AcademicYearId)`** để không mất buổi đi lễ/học ở lớp cũ.

#### Bước 4: Gợi ý điểm theo công thức & Lưu bền vững vào Redis (Draft / Dry-run) (Patch #5)
* Hiển thị nổi bật **Điểm gợi ý** (`0.0` ➔ `10.0`), dòng diễn giải công thức chi tiết và **ĐTB Học kỳ dự kiến**.
* **Chế độ Chấm thật (`HEAD`):**
  * **Lưu điểm (Đưa vào Bước 5):** Ghi vào Redis `draft:attendance_score:{year}:{sem}:{class}:{user}:{student}` (TTL 12h), ẩn khỏi bộ lọc chưa chấm ở Bước 3 và tự chuyển sang học sinh tiếp theo.
  * **Sửa tay:** Mở ô nhập (`min="0"`, `max="10"`, `step="0.1"`) + lý do ngoại lệ trước khi đưa xuống Bước 5.
* **Chế độ Dry-run (`HEAD` hoặc `Admin`):**
  * **Lưu thử em này vào Redis (TTL 12h):** Ghi JSON vào `dryrun:score:...` (TTL 12h).
  * **Tính thử nhanh toàn bộ lớp vào Redis (TTL 12h):** Chạy công thức cho toàn bộ danh sách chưa chấm và ghi qua Redis Batch (mỗi key TTL `12 giờ`).

#### Bước 5: Danh sách tổng hợp từ Bước 4 & Chốt Lưu thật / Kết thúc Dry-run
* Nạp bền vững từ Redis (`draft:attendance_score:...` hoặc `dryrun:score:...`), hiển thị: `STT`, `Mã thiếu nhi`, `Tên Thánh & Họ Tên`, `Điểm chuyên cần` (`Tự động`, `Sửa tay + Lý do`, hoặc `Redis Dry-run - TTL 12h`), `ĐTB Học kỳ tạm thời`, `Xếp loại dự kiến`, cùng 2 nút từng dòng: **Sửa lại** và **Xóa khỏi danh sách** (`DEL` key Redis).
* **Bộ nút hành động theo vai trò & chế độ:**
  * **Chấm thật (`HEAD`):** Nút **`Lưu vào Sổ điểm (N học sinh)`** $\rightarrow$ Transaction ghi `GradeRecords` + `AttendanceScoreAuditLogs`, tính lại ĐTB HK thật, xóa sạch `draft:attendance_score:...`.
  * **Dry-run (`HEAD`):** Song song 2 nút: (1) **`Chốt & Lưu thật vào Sổ điểm (N học sinh)`** (tự tạo cột `ATTENDANCE` nếu dùng hệ số giả định, ghi DB, xóa sạch `dryrun:*`, thoát Dry-run) và (2) **`Kết thúc Dry-run (Không lưu)`** (xóa sạch `dryrun:*`, không ghi DB).
  * **Dry-run (`Admin`):** Chỉ hiển thị **`Kết thúc Dry-run (Không lưu)`**; ẩn/chặn tuyệt đối nút lưu thật.

---

## 5. Tích hợp Bảng điểm (`/Grades`) & Quy tắc Tính ĐTB Học kỳ (Patch #7)

1. **Nguyên tắc 1 — Bắt buộc có Cột Điểm Chuyên Cần mới tính ĐTB HK:**
   * Nếu lớp/học kỳ chưa có cột `ScoreType == "ATTENDANCE"` trong `GradeConfigurations`, hoặc giá trị `GradeRecords.Score` tại cột Chuyên cần của học sinh đang `NULL` (chưa chốt thật từ Bước 5), `GradeCalculationService.CalculateSemesterAverage` **phải trả về `null`** — ô **ĐTB Học kỳ** và **Xếp loại** trên `/Grades` hiển thị `Chưa đủ cột (Thiếu Chuyên cần)` hoặc `---` (tuyệt đối không tự coi `NULL` là `0.0`).
2. **Nguyên tắc 2 — Công thức ĐTB Học kỳ có trọng số:**
   $$\text{ĐTB}_{\text{HK}} = \frac{\sum (\text{Điểm}_i \times \text{Hệ số}_i) + (\text{Điểm Chuyên cần} \times \text{Hệ số}_{\text{CC}})}{\sum \text{Hệ số}_i + \text{Hệ số}_{\text{CC}}}$$
3. **Nguyên tắc 3 — Đồng bộ Hai Chiều khi Sửa Điểm Thành Phần trên `/Grades`:**
   * Khi GLV đã chốt điểm Chuyên cần từ Bước 5 rồi sau đó sửa inline điểm 15 phút / 1 tiết / Thi học kỳ qua `POST /Grades/SaveSingleCell`, hàm tính ĐTB HK tự động đọc luôn điểm cột `ATTENDANCE` đã lưu trong `GradeRecords` để cập nhật lại ĐTB HK tức thì, không yêu cầu quay lại màn hình 5 bước.
4. **Nguyên tắc 4 — Khóa Nhập Trực Tiếp Cột Chuyên Cần trên Sổ Điểm (`/Grades/Index`):**
   * Trên màn hình Sổ điểm (`/Grades/Index`, cả chế độ Desktop table lẫn Mobile cards), ô điểm của cột có `ScoreType == "ATTENDANCE"` **tuyệt đối không hiển thị `<input>` cho nhập tay trực tiếp** và ẩn nút xóa cột `X`.
   * Với tài khoản có quyền (`Admin` hoặc GLV Chủ nhiệm `RoleInClass = 'HEAD'` của lớp), ô điểm Chuyên cần hiển thị dạng nút liên kết chỉ đọc chuyển thẳng sang `/Grades/AttendanceScoreReview?classId={classId}&semester={semester}&studentId={studentId}` (tự động chọn đúng thiếu nhi tương ứng để rà soát/điều chỉnh). Với các vai trò khác, hiển thị nhãn chỉ đọc kèm biểu tượng khóa.
   * Ở Backend (`POST /Grades/SaveSingleCell`), hệ thống chặn cứng trả `400 BadRequest` kèm `redirectUrl` nếu nhận yêu cầu ghi trực tiếp vào cột `ScoreType == "ATTENDANCE"`.

---

## 6. Thiết kế Schema Database Bổ sung & Hybrid Formula JSON

### 6.1. Sơ đồ ER mở rộng (`GradeConfigurations` + 2 Bảng mới)

```mermaid
erDiagram
    AcademicYears ||--o{ GradeConfigurations : "1 - N"
    Classes ||--o{ GradeConfigurations : "1 - N (nullable)"
    GradeConfigurations ||--o{ GradeRecords : "1 - N"
    Enrollments ||--o{ GradeRecords : "1 - N"
    AcademicYears ||--o{ AttendanceGradingConfigs : "1 - N"
    Classes ||--o{ AttendanceGradingConfigs : "1 - N"
    Enrollments ||--o{ AttendanceScoreAuditLogs : "1 - N"
    GradeConfigurations ||--o{ AttendanceScoreAuditLogs : "1 - N"
    Users ||--o{ AttendanceScoreAuditLogs : "UpdatedByUserId"

    GradeConfigurations {
        int Id PK
        int AcademicYearId FK
        varchar GradeLevel
        int ClassRoomId FK "NULL = Global ALL"
        int Semester "1 = HK1, 2 = HK2"
        varchar ScoreType "ATTENDANCE (new)"
        varchar DisplayName "Chuyên cần"
        int WeightFactor "1 | 2 | 3"
        int ColumnIndex
        bool IsSacramentExam "false"
        bool IsRequired "true"
    }

    AttendanceGradingConfigs {
        bigint Id PK
        int AcademicYearId FK
        int ClassRoomId FK
        int Semester "1 | 2"
        date FromDate "Biên bắt đầu UTC+7"
        date ToDate "Biên kết thúc UTC+7"
        jsonb FormulaJson "Hybrid Formula Schema"
        bigint UpdatedByUserId FK
        timestamp UpdatedAt
    }

    AttendanceScoreAuditLogs {
        bigint Id PK
        long GradeRecordId FK "nullable"
        long EnrollmentId FK
        int GradeConfigurationId FK
        decimal OldScore "nullable"
        decimal SuggestedScore "nullable"
        decimal FinalScore "0.00..10.00"
        bool IsManualOverride
        varchar ManualNote
        jsonb FormulaSnapshotJson
        varchar ActionSource "STEP5_REAL | STEP5_DRYRUN_COMMIT"
        bigint UpdatedByUserId FK
        varchar UpdatedBy
        varchar IpAddress
        timestamp CreatedAt
    }
```

### 6.2. Cấu trúc JSON lưu Công thức Kết hợp (Hybrid Formula Schema)

```json
{
  "attendanceColumnWeight": 1,
  "baseScore": 8.0,
  "minScore": 0.0,
  "maxScore": 10.0,
  "roundingDecimals": 1,
  "criteria": [
    {
      "id": "thursday_mass",
      "label": "Đi lễ Thứ 5",
      "enabled": true,
      "perSessionRules": [
        {
          "enabled": true,
          "targetStatus": "PRESENT",
          "operation": "ADD",
          "pointsPerSession": 0.1
        }
      ],
      "conditionalRules": {
        "enabled": true,
        "targetStatus": "PRESENT",
        "matchMode": "BEST_SINGLE_MATCH",
        "conditions": [
          { "operator": "EQUALS", "value": 0, "operation": "SUBTRACT", "points": 0.5 },
          { "operator": "BETWEEN", "minValue": 1, "maxValue": 3, "operation": "ADD", "points": 0.25 },
          { "operator": "BETWEEN", "minValue": 4, "maxValue": 6, "operation": "ADD", "points": 0.5 },
          { "operator": "GREATER_THAN", "value": 6, "operation": "ADD", "points": 1.0 }
        ]
      }
    },
    {
      "id": "sunday_class",
      "label": "Học Giáo lý Chúa Nhật",
      "enabled": true,
      "perSessionRules": [
        {
          "enabled": true,
          "targetStatus": "ABSENT_UNEXCUSED",
          "operation": "SUBTRACT",
          "pointsPerSession": 0.5
        },
        {
          "enabled": true,
          "targetStatus": "LATE",
          "operation": "SUBTRACT",
          "pointsPerSession": 0.2
        }
      ],
      "conditionalRules": {
        "enabled": true,
        "targetStatus": "ABSENT_UNEXCUSED",
        "matchMode": "SUM_ALL_MATCHED",
        "conditions": [
          { "operator": "EQUALS", "value": 0, "operation": "ADD", "points": 0.5 },
          { "operator": "GREATER_THAN", "value": 3, "operation": "SUBTRACT", "points": 1.0 }
        ]
      }
    },
    {
      "id": "sunday_mass",
      "label": "Đi lễ Chúa Nhật",
      "enabled": true,
      "perSessionRules": [
        {
          "enabled": true,
          "targetStatus": "PRESENT",
          "operation": "ADD",
          "pointsPerSession": 0.1
        }
      ],
      "conditionalRules": {
        "enabled": true,
        "targetStatus": "PRESENT",
        "matchMode": "BEST_SINGLE_MATCH",
        "conditions": [
          { "operator": "LESS_THAN", "value": 10, "operation": "SUBTRACT", "points": 1.0 },
          { "operator": "GREATER_THAN", "value": 15, "operation": "ADD", "points": 0.5 }
        ]
      }
    }
  ]
}
```

---

## 7. Yêu cầu Responsive (Web App vs. Web Mobile — Tương thích `FEAT-P5-02`)

Tuân thủ kiến trúc phân nhánh `@if (isMobile)` tại `Views/Shared/_Layout.cshtml`, giữ vùng chạm tối thiểu `44x44px` (`.touch-target-44`), tôn trọng `env(safe-area-inset-*)`, **không dùng `backdrop-filter: blur(...)`** trên thanh cố định và không để thanh CTA đáy che khuất nội dung:

| Tiêu chí | Giao diện Web App (Desktop) | Giao diện Web Mobile (`isMobile == true`) |
| :--- | :--- | :--- |
| **Banner Dry-run / Draft** | Banner cam/vàng toàn chiều rộng trên Header (*"ĐANG BẬT CHẾ ĐỘ DRY-RUN (CHẠY THỬ - KHÔNG LƯU DATABASE, LƯU TẠM REDIS)"*) + Switch chuyển `Chấm thật / Dry-run` kèm số bản ghi Redis (TTL 12h). | Dải nhãn gọn *"CHẾ ĐỘ DRY-RUN"* ngay trên Header + chip chuyển nhanh `Dry-run`; giữ gọn thông tin lớp chủ nhiệm trên 1 dòng. |
| **Tiền kiểm Hệ số** | Bootstrap Modal căn giữa màn hình khi chưa có cột `ATTENDANCE` (hỗ trợ chọn Hệ số giả định khi Dry-run); tự bỏ qua nếu đã có. | Bottom Sheet trượt từ cạnh dưới với nút chọn lớn `44px`; tự bỏ qua nếu đã có. |
| **Bước 1 (Khung thời gian)** | Nút chuyển `Học kì 1` / `Học kì 2`, bộ chọn khoảng ngày `From - To` và nút `Lưu khung thời gian` nằm ngang trên 1 hàng. | Dropdown chọn `Thời gian: Học kì 1 (Tùy chỉnh)` + 2 ô ngày xếp gọn 2 cột. |
| **Bước 2 (Công thức kết hợp)** | Nhãn `Cột điểm Chuyên cần: Hệ số X (Đã chọn trước khi vào)` + 3 thẻ tiêu chí đặt cạnh nhau theo lưới ngang; mỗi tiêu chí tách rõ **Khối A (Theo buổi)** và **Khối B (Điều kiện bậc thang `+ Thêm khoảng`)**. | Khối tóm tắt công thức + Accordion từng tiêu chí xếp dọc; tự hiện nhãn cảnh báo màu vàng nếu dùng toán tử `< K` bao gồm mốc `0`. |
| **Bước 3 (Search & Thống kê)** | Cột trái: Dropdown chọn học sinh, ô Search Tên/Mã số, Checkbox `Chưa có điểm chuyên cần`. Cột phải: 3 thẻ thống kê (`Đi lễ Thứ 5` có donut chart, `Học Giáo lý CN`, `Đi lễ Chúa Nhật`). | Ô Search Tên/Mã số + Chip lọc *"Chưa có điểm"* phía trên; 3 dòng thống kê gọn gàng (`Lễ T5`, `Học CN`, `Lễ CN`). |
| **Bước 4 & Bước 5** | Bước 4 hiển thị nổi bật `ĐIỂM GỢI Ý CHUYÊN CẦN: X.X / 10` + `ĐTB HK TẠM TÍNH` + diễn giải + 2 nút `LƯU TẠM (VÀO REDIS DRY-RUN)` / `ĐIỀU CHỈNH TAY`. Bước 5 là bảng Review Queue bên trái + cụm 2 nút `LƯU THẬT VÀO DATABASE & TÍNH ĐTB HK` và `KẾT THÚC DRY-RUN (KHÔNG LƯU)` bên phải kèm chú thích bắt buộc. | Bước 4 dạng thẻ nổi bật viền cam với nút CTA toàn chiều rộng; Bước 5 dạng danh sách thẻ gọn kèm 2 nút CTA toàn chiều rộng (`LƯU THẬT VÀO DATABASE`, `KẾT THÚC DRY-RUN (HỦY)`) tôn trọng Safe Area đáy. |

---

## 8. Phân rã 7 Sub-Tasks Kỹ thuật (Ánh xạ File Đích trong Solution)

| Mã Sub-task | Tên công việc | Tầng xử lý & File Đích Dự kiến | Mô tả chi tiết |
| :--- | :--- | :--- | :--- |
| **TASK-ATT-01** | Policy phân quyền Chủ nhiệm (`RoleInClass = 'HEAD'`), Chế độ Dry-run & Kiểm tra Khóa sổ | `Extensions/ServiceCollectionExtensions.cs`, `Security/`, `Services/GradePermissionService.cs`, `Controllers/GradesController.cs` | Chỉ cho phép `Admin` hoặc `Teacher` có bản ghi `ClassTeachers.RoleInClass == "HEAD"` tại lớp đó trong niên khóa hiện hành (chặn cứng `MEMBER`, `DEPUTY`, `ProbationaryTeacher`, `Parent` và chéo lớp `classId`). Kết hợp `StaffSelfActionGuard`. Chặn mọi ghi thật vào PostgreSQL nếu user là `Admin` hoặc `ClassRoom.IsGradeLocked == true`. |
| **TASK-ATT-02** | Luồng Tiền kiểm Hệ số cột điểm Chuyên cần & Hệ số Giả định Dry-run | `Controllers/GradesController.cs`, `Views/Grades/Index.cshtml`, `Views/Grades/AttendanceScoreReview.cshtml` | Kiểm tra cột `GradeConfigurations` có `ScoreType == "ATTENDANCE"` trước khi vào màn hình 5 bước: nếu đã có thì bỏ qua và nạp sẵn `WeightFactor`; nếu chưa có thì hiện Modal/Bottom Sheet chọn hệ số thật (`1/2/3`, ghi DB + `InvalidateGradeConfigsCacheAsync`) hoặc chọn **Hệ số giả định** lưu vào `dryrun:meta:...` trên Redis (Admin / Dry-run / Khóa sổ). Đồng thời chặn xóa cột `ScoreType == "ATTENDANCE"` tại `DeleteCustomColumn`. |
| **TASK-ATT-03** | Quản lý Khung thời gian `From - To` (`UTC+7`) & Công thức Kết hợp | `Models/Entities/AttendanceGradingConfig.cs` *(NEW)*, `Data/ParishDbContext.cs`, `Services/VietnamTimeHelper.cs`, `script/20261208_GradeConfigurations_AttendanceScoreColumn_Semester.sql` | Lưu `FromDate`, `ToDate` (quy đổi chuẩn biên ngày `UTC+7` qua `VietnamTimeHelper`) và `FormulaJson` (`perSessionRules` + `conditionalRules` với `BEST_SINGLE_MATCH` / `FIRST_MATCH` / `SUM_ALL_MATCHED`, làm tròn 1 chữ số thập phân) vào bảng `AttendanceGradingConfigs`; khi Dry-run lưu tạm vào `dryrun:meta:{year}:{sem}:{class}:{user}` (TTL 12h). |
| **TASK-ATT-04** | Xây dựng `IRedisAttendanceReviewService` (`dryrun:*` & `draft:*`, TTL 12h) | `Interface/Services/IRedisAttendanceReviewService.cs` *(NEW)*, `Services/RedisAttendanceReviewService.cs` *(NEW)*, `Models/DTOs/AttendanceScoreReviewDtos.cs` *(NEW)* | Triển khai thao tác `StackExchange.Redis` (`IDatabase`) cho `dryrun:score:{year}:{sem}:{class}:{user}:{student}`, `dryrun:meta:...` và `draft:attendance_score:{year}:{sem}:{class}:{user}:{student}` với **TTL cố định `TimeSpan.FromHours(12)`**, hỗ trợ lưu 1 em, lưu Batch toàn lớp, đọc qua `SCAN`, xóa 1 em (`DEL`) và dọn phiên (`SCAN` + `DEL`). **Cô lập tuyệt đối khỏi `ATT:*` và mọi background sync job.** |
| **TASK-ATT-05** | API lọc danh sách chưa có điểm & Thống kê xuyên lớp `[From, To]` (`UTC+7`) | `Services/AttendanceScoreReviewService.cs` *(NEW)*, `Controllers/GradesController.cs` | Trả danh sách học sinh lớp chủ nhiệm tìm theo **Tên** (có dấu/không dấu) hoặc **Mã số** (`StudentCode` + `StudentCodeHistories`), loại trừ các em đã có điểm `ATTENDANCE` trong `GradeRecords` hoặc đã nằm trong Redis (`draft:*` / `dryrun:*`), thống kê `Lễ T5`, `Học CN`, `Lễ CN` gom theo `(StudentId, AcademicYearId)` trong biên `UTC+7` (hỗ trợ chuyển lớp giữa kỳ) và trả kèm các cột điểm hiện tại để tính ĐTB HK tạm thời. |
| **TASK-ATT-06** | Phát triển giao diện Web App & Web Mobile 5 bước, Formula Engine & Dry-run | `Views/Grades/AttendanceScoreReview.cshtml` *(NEW)*, `wwwroot/js/attendance-score-review.js` *(NEW)*, `wwwroot/css/mobile-layout.css`, `Services/FeatureNavigationService.cs` | Xây dựng UI 5 bước hỗ trợ Desktop + Mobile-First (`@if (isMobile)`), nút mở từ `/Grades/Index` & Taskbar (`ACD_ATTENDANCE_SCORE_REVIEW`), bộ chuyển `Chấm thật / Dry-run`, tính real-time công thức kết hợp (chống chồng chéo, cảnh báo `< K`, làm tròn 1 chữ số, kẹp `[0.0, 10.0]`), lưu từng em/toàn lớp vào Redis (TTL 12h), khôi phục Bước 5 khi F5, chốt lưu thật hoặc `Kết thúc Dry-run (Không lưu)`. |
| **TASK-ATT-07** | API `Lưu vào Sổ điểm`, `AttendanceScoreAuditLogs` & Đồng bộ Tính lại ĐTB Học kỳ | `Models/Entities/GradeAuditLog.cs` *(NEW)*, `Services/GradeCalculationService.cs`, `Controllers/GradesController.cs`, `tests/ManagerStudentCaltholic.Tests/` | Xây dựng action `SaveAttendanceScoresToGradebook`: validate `0.0 <= score <= 10.0`, tự tạo cột `ATTENDANCE` nếu đang dùng hệ số giả định, Upsert `GradeRecords` + ghi `AttendanceScoreAuditLogs` trong 1 transaction (`CreateExecutionStrategy`), cập nhật `GradeCalculationService.CalculateSemesterAverage` (thiếu cột/điểm `ATTENDANCE` thì trả `null`, không tính ĐTB HK; `SaveSingleCell` tự kế thừa cột `ATTENDANCE`), làm mới cache và `SCAN` + `DEL` sạch key Redis của phiên. Bổ sung unit tests xUnit cho Formula Engine, biên `0.0..10.0`, `UTC+7` và quy tắc ĐTB HK. |

---

## 9. Hướng dẫn Sử dụng SQL Script Tạo Cột Chuyên Cần Theo Học Kỳ

* **Đường dẫn script:** `script/20261208_GradeConfigurations_AttendanceScoreColumn_Semester.sql`
* **Tương thích:** PostgreSQL chạy trực tiếp trên **pgAdmin Query Tool** (100% idempotent, không dùng meta-command của `psql`).
* **Các thành phần script thực thi:**
  1. Tạo Partial Unique Index chống trùng cột `ScoreType = 'ATTENDANCE'` theo lớp (`UX_GradeConfigurations_Attendance_PerClass`) và toàn niên khóa (`UX_GradeConfigurations_Attendance_Global`), kèm composite index tăng tốc Pre-check.
  2. Tự động khởi tạo cột điểm **`Chuyên cần`** (`ScoreType = 'ATTENDANCE'`, `IsRequired = TRUE`, `IsSacramentExam = FALSE`) theo từng học kỳ (**HK1 = `1`**, **HK2 = `2`**) cho niên khóa hiện hành (`AcademicYears.IsCurrent = TRUE`) với 2 chế độ linh hoạt cấu hình ngay đầu khối `DO $$`:
     * `v_scope_mode := 'PER_CLASS'` *(Mặc định khuyến nghị)*: Tạo cột độc lập cho từng lớp chưa bị xóa (`IsDeleted = FALSE`) để mỗi lớp tùy biến Hệ số (`WeightFactor = 1 / 2 / 3`) độc lập nhau.
     * `v_scope_mode := 'GLOBAL_ALL'`: Tạo 1 cột dùng chung cho toàn niên khóa (`GradeLevel = 'ALL'`, `ClassRoomId = NULL`) cho mỗi học kỳ.
  3. Tạo bảng `AttendanceGradingConfigs` (khung ngày `FromDate`–`ToDate` + `FormulaJson`) và bảng `AttendanceScoreAuditLogs` (lưu vết kiểm toán chốt điểm chuyên cần).
  4. Đồng bộ idempotent nút chức năng `ACD_ATTENDANCE_SCORE_REVIEW` vào `FeaturePermissionRules`.
  5. Chạy câu `SELECT` kiểm chứng kết quả ngay sau `COMMIT;`.
* **Lưu ý Cache sau khi chạy Script trên môi trường đang bật Redis:** `GradesController.Index` cache cấu hình cột điểm trong Redis (`ParishQLGL:grade_configs:year:{yearId}:grade:{gradeLevel}:class:{classId}`, TTL `3 giờ`). Sau khi chạy script trực tiếp trên pgAdmin ở môi trường Production/Staging, cần xóa các key `ParishQLGL:grade_configs:*` trên Redis (hoặc đợi hết TTL / gọi endpoint làm mới cache) để cột điểm Chuyên cần hiển thị tức thì trên `/Grades`.

---

## 10. Tiêu chí Nghiệm thu (Definition of Done)

1. **Tiền kiểm Hệ số & Hệ số Giả định:** Khi mở từ Taskbar hoặc Bảng điểm, nếu đã có cột điểm Chuyên cần (`ScoreType = 'ATTENDANCE'`) thì tự động đi thẳng vào màn hình và không hỏi lại; nếu chưa có thì bắt buộc chọn hệ số thật (Chấm thật) hoặc **Hệ số giả định** (Admin / Dry-run / Khóa sổ).
2. **Bảo mật & Phân quyền Chủ nhiệm (`RoleInClass = 'HEAD'`):** Chỉ tài khoản `Teacher` giữ chức vụ `HEAD` của lớp và `Admin` truy cập được trang (chặn cứng `MEMBER`, `DEPUTY`, `ProbationaryTeacher`, `Parent`). Chủ nhiệm chỉ xem, chạy Dry-run và chốt điểm được đúng lớp mình làm `HEAD`.
3. **Định danh Redis Đa ngữ cảnh, TTL 12h & Cô lập Đồng bộ:** Toàn bộ key `dryrun:score:{academic_year_id}:{semester}:{class_id}:{user_id}:{student_id}` và `draft:attendance_score:...` đều có **TTL = 12 giờ (`43.200` giây)**, không lẫn dữ liệu giữa HK1/HK2 hay giữa các user khác nhau; mọi thuật toán đồng bộ chính thức **tuyệt đối không đọc dữ liệu từ `dryrun:*` hay `draft:attendance_score:*`**.
4. **Công thức Kết hợp, Chống Chồng Chéo, Làm Tròn & Kẹp Biên $\ge 0$:** Hỗ trợ kết hợp đồng thời quy tắc **Theo từng buổi** và điều kiện **`=`, `Trong khoảng`, `>`, `<`** với chế độ `BEST_SINGLE_MATCH` / `FIRST_MATCH` / `SUM_ALL_MATCHED`, cảnh báo khi `< K` bao gồm mốc `0`, làm tròn 1 chữ số thập phân và **không bao giờ cho ra điểm `< 0.0`**.
5. **Múi giờ `UTC+7` & Chuyển lớp Giữa kỳ:** Khung thời gian `From - To` quy đổi đúng biên ngày Việt Nam (`UTC+7`) sang `UTC` và thống kê chuyên cần gom theo `(StudentId, AcademicYearId)` để không làm mất buổi đi lễ/học của thiếu nhi mới chuyển lớp.
6. **Lưu bền vững Bước 4 $\rightarrow$ Bước 5 & Tính lại ĐTB Học kỳ:** F5 tải lại trang không làm mất danh sách học sinh đã lưu tạm ở Bước 5; khi bấm **Lưu vào Sổ điểm** (hoặc **Chốt & Lưu thật**), dữ liệu được ghi chính thức vào PostgreSQL (`GradeRecords` + `AttendanceScoreAuditLogs`), xóa sạch key Redis của phiên và tự động tính lại **Điểm Trung bình Học kỳ** (thiếu cột chuyên cần thì không tính ĐTB HK; sửa điểm thành phần sau đó trên `/Grades` tự động kế thừa cột chuyên cần đã lưu).

---

## 11. Mở rộng Mẫu chuẩn Giáo xứ & Quy ước 2026–2027 (`FEAT-ATT-SAMPLE`)

- Chi tiết đầy đủ xem tại `AI-Knowledge/05-FEATURES/FEAT-ATT-SAMPLE-FORMULA-PRESET.md`.
- Bổ sung bảng `AttendanceFormulaConfigs` (`PARISH_SAMPLE` / `CLASS_CUSTOM`) lưu mẫu công thức chuẩn toàn Giáo xứ kèm `ReferencePdfFileId` (`CloudMediaFiles`, category `ATTENDANCE_RULE_PDF`) và bản tùy chỉnh riêng từng lớp.
- Hỗ trợ chế độ `FormulaMode = "PARISH_STANDARD"` với 3 cột phụ hiển thị trong `AttendanceScoreReview` (CC Đi học gồm Có phép + Không phép/nhắc xin đúng hạn, CC Đi lễ CN quy đổi 2 buổi không XH = 1 buổi XH và tự động miễn cho Tiền KT/KT 1A/1B, Cộng Lễ T5 cộng vào TB Chuyên cần sau khi tính và chặn trần 10.0). **Sổ điểm `/Grades/Index` và `GradeConfigurations` vẫn giữ duy nhất 1 cột `ATTENDANCE`.**
