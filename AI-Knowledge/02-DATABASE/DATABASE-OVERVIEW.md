# DATABASE OVERVIEW & CODE-TO-DATABASE MAPPING

## A. Database Architecture
Hệ thống sử dụng cơ sở dữ liệu quan hệ **PostgreSQL** kết hợp với Object-Relational Mapper (ORM) là **Entity Framework Core 8** (`Npgsql.EntityFrameworkCore.PostgreSQL`). 
- Phương pháp tiếp cận: Code-First Entity Mapping (`ParishDbContext` định nghĩa 48 `DbSet<T>`). Trạng thái schema và migrations trên PostgreSQL trước Phase 6 đã được xác nhận áp dụng và kiểm chứng (`ISS-AUD-002` verified; DDL bổ sung cho 3 bảng giáo án có sẵn tại `script/seed-curriculum-data.sql`, thư mục `ManagerStudentCaltholic/Migrations/` hiện để trống sau commit `cfb2b5e`). Đối với Phase 6 (`TASK-01` & `TASK-02.2`), các cột/index mới trên `Users` (`LinkedStudentId`), `Classes` (`Session`) và `Students` (`FirstCommunionDate`, `BaoDongPromiseDate`, `CatechistPromiseDate`) đã được ánh xạ trong `ParishDbContext.cs` kèm script SQL pgAdmin tại `script/20261120_Users_Classes_Students_FeaturePermissionRules_Phase6.sql`. Đối với `FEAT-P5-08` (commit `4589783`), bảng `CloudMediaFiles` và 6 khóa ngoại nullable (`ON DELETE SET NULL`) trên `ClassLessonDocuments`, `ClassCurriculumDocuments`, `ClassCurriculumVersions`, `RoomIncidentReports`, `Students`, `Users` đã được ánh xạ trong `ParishDbContext.cs` kèm script SQL pgAdmin idempotent tại `script/20261123_CloudMediaFiles_GoogleDrive_FeatP5_08.sql` (cần chạy trực tiếp trên pgAdmin trước khi kích hoạt upload thực tế). Đối với `FEAT-P6-02` (`2026-12-08`), 2 bảng mới `AttendanceGradingConfigs` và `AttendanceScoreAuditLogs` cùng các partial unique index cho `GradeConfigurations.ScoreType = 'ATTENDANCE'` đã được ánh xạ trong `ParishDbContext.cs` kèm script SQL pgAdmin idempotent tại `script/20261208_GradeConfigurations_AttendanceScoreColumn_Semester.sql`. Đối với `FEAT-EVT-POPUP` (`2026-12-18` ➔ `2026-12-19`), 2 bảng mới `InAppPopups` (`ISoftDelete`, `PriorityLevel`, `ContentHtml` nullable) và `InAppPopupBackgroundSchedules` đã được ánh xạ trong `ParishDbContext.cs` kèm 3 script SQL pgAdmin tại `script/20261218_InAppPopups_BackgroundSchedules_FeatEvtPopup.sql`, `script/20261219_InAppPopups_ContentHtml_Nullable.sql` và `script/20261219_InAppPopups_PriorityLevel.sql`.
- Global Query Filters: Được áp dụng để tự động loại bỏ các bản ghi đã xóa mềm (Soft Delete) có cờ `IsDeleted = true` trên các thực thể gốc (`Student`, `ClassRoom`, `Enrollment`, `PromotionRuleConfig`, `StudentRegistrationRequest`, `StudentSacramentRecord`, `SacramentApprovalBatch`, `MassCampaign`, `CloudMediaFile`, `InAppPopup`), đồng thời áp dụng Matching Global Query Filter trên các thực thể phụ thuộc bắt buộc (`AbsenceRequest`, `AttendanceRuleConfig`, `ClassLessonDocument`, `Attendance`, `AttendanceAuditLog`, `ClassTeacher`, `ClassSchedule`, `ClassLessonPlan`, `ClassCurriculumDocument`, `ClassCurriculumVersion`, `GradeRecord`, `SacramentApprovalItem`, `MassCampaignRecord`, `StudentCodeHistory`, `AttendanceDisputeRequest`, `StaffQuickLookupLog`, `GradeAuditLog`, `InAppPopupBackgroundSchedule`) nhằm đồng bộ trạng thái lọc theo cha và triệt tiêu cảnh báo `PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning` của EF Core.
- Query Splitting: Cấu hình mặc định `QuerySplittingBehavior.SplitQuery` trong `ServiceCollectionExtensions.AddDatabaseConfiguration` (`UseNpgsql`) và sử dụng tường minh `.AsSplitQuery()` tại các truy vấn nạp nhiều collection navigation (`ClassesController`, `LookupController`, `PrintReportsController`, `ClassEvaluationService`, `StaffStudentLookupService`) để tránh Cartesian explosion và cảnh báo `MultipleCollectionIncludeWarning`.
- Data Protection/Concurrency: Sử dụng Database Transactions (`BeginTransactionAsync`) và Execution Strategy để đảm bảo tính toàn vẹn dữ liệu khi thực thi các tác vụ hàng loạt (Batch Upsert, Promotion Rollover).

## B. Code-to-Database Mapping (Xác nhận từ ORM)
Mối liên hệ giữa C# Code và Database được xác nhận thông qua cấu hình `ParishDbContext.cs`.

| C# Entity Class (Model) | DbSet Property | Database Table | Mapping Type | Evidence |
|---|---|---|---|---|
| `Student` | `Students` | `Students` | ORM Confirmed | `ParishDbContext.cs` |
| `AcademicYear` | `AcademicYears` | `AcademicYears` | ORM Confirmed | `ParishDbContext.cs` |
| `ClassRoom` | `Classes` | `Classes` | ORM Confirmed | `ParishDbContext.cs` |
| `Enrollment` | `Enrollments` | `Enrollments` | ORM Confirmed | `ParishDbContext.cs` |
| `Attendance` | `Attendances` | `Attendances` | ORM Confirmed | `ParishDbContext.cs` |
| `AttendanceAuditLog` | `AttendanceAuditLogs` | `AttendanceAuditLogs` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("AttendanceAuditLogs")`) |
| `ClassTeacher` | `ClassTeachers` | `ClassTeachers` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("ClassTeachers")`) |
| `User` | `Users` | `Users` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("Users")`) |
| `RefreshToken` | `RefreshTokens` | `RefreshTokens` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("RefreshTokens")`) |
| `Announcement` | `Announcements` | `Announcements` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("Announcements")`) |
| `BuildingZone` | `BuildingZones` | `BuildingZones` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("BuildingZones")`) |
| `ClassRoomLocation` | `ClassRoomLocations` | `ClassRoomLocations` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("ClassRoomLocations")`) |
| `RoomIncidentReport` | `RoomIncidentReports` | `RoomIncidentReports` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("RoomIncidentReports")`) |
| `ClassSchedule` | `ClassSchedules` | `ClassSchedules` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("ClassSchedules")`) |
| `BranchHeadAssignment` | `BranchHeadAssignments` | `BranchHeadAssignments` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("BranchHeadAssignments")`) |
| `UserRoleHistory` | `UserRoleHistories` | `UserRoleHistory` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("UserRoleHistory")`) |
| `ClassLessonDocument` | `ClassLessonDocuments` | `ClassLessonDocuments` | ORM Confirmed | `ParishDbContext.cs` |
| `GradeConfiguration` | `GradeConfigurations` | `GradeConfigurations` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("GradeConfigurations")`) |
| `GradeRecord` | `GradeRecords` | `GradeRecords` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("GradeRecords")`) |
| `AbsenceRequest` | `AbsenceRequests` | `AbsenceRequests` | ORM Confirmed | `ParishDbContext.cs` |
| `AttendanceRuleConfig` | `AttendanceRuleConfigs` | `AttendanceRuleConfigs` | ORM Confirmed | `ParishDbContext.cs` |
| `GradeColumn` | `GradeColumns` | `grade_columns` | ORM Confirmed | `GradeColumn.cs` (`[Table("grade_columns")]`) |
| `StudentGrade` | `StudentGrades` | `student_grades` | ORM Confirmed | `StudentGrade.cs` (`[Table("student_grades")]`) |
| `AttendanceScoreRule` | `AttendanceScoreRules` | `attendance_score_rules` | ORM Confirmed | `AttendanceScoreRule.cs` (`[Table("attendance_score_rules")]`) |
| `GradingFormula` | `GradingFormulas` | `grading_formulas` | ORM Confirmed | `GradingFormula.cs` (`[Table("grading_formulas")]`) |
| `StudentGradeSummary` | `StudentGradeSummaries` | `student_grade_summaries` | ORM Confirmed | `GradingFormula.cs` (`[Table("student_grade_summaries")]`) |
| `TeacherClass` | `TeacherClasses` | `teacher_classes` | ORM Confirmed | `TeacherClass.cs` (`[Table("teacher_classes")]`) |
| `ParentMessageTemplate` | `ParentMessageTemplates` | `parent_message_templates` | ORM Confirmed | `ParentMessageTemplate.cs` (`[Table("parent_message_templates")]`) |
| `StudentRegistrationRequest` | `StudentRegistrationRequests` | `student_registration_requests`| ORM Confirmed | `StudentRegistrationRequest.cs` (`[Table("student_registration_requests")]`) |
| `PromotionRuleConfig` | `PromotionRuleConfigs` | `PromotionRuleConfigs` | ORM Confirmed | `ParishDbContext.cs` |
| `StudentSacramentRecord` | `StudentSacramentRecords` | `StudentSacramentRecords` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("StudentSacramentRecords")`) |
| `SacramentApprovalBatch` | `SacramentApprovalBatches` | `SacramentApprovalBatches`| ORM Confirmed | `ParishDbContext.cs` (`ToTable("SacramentApprovalBatches")`) |
| `SacramentApprovalItem` | `SacramentApprovalItems` | `SacramentApprovalItems` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("SacramentApprovalItems")`) |
| `MassCampaign` | `MassCampaigns` | `MassCampaigns` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("MassCampaigns")`) |
| `MassCampaignRecord` | `MassCampaignRecords` | `MassCampaignRecords` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("MassCampaignRecords")`) |
| `StudentCodeHistory` | `StudentCodeHistories` | `StudentCodeHistories` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("StudentCodeHistories")`) |
| `AttendanceDisputeRequest` | `AttendanceDisputeRequests` | `AttendanceDisputeRequests` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("AttendanceDisputeRequests")`) |
| `FeaturePermissionRule` | `FeaturePermissionRules` | `FeaturePermissionRules` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("FeaturePermissionRules")`) |
| `StaffQuickLookupLog` | `StaffQuickLookupLogs` | `StaffQuickLookupLogs` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("StaffQuickLookupLogs")`), `StaffQuickLookupLog.cs` (`[Table("StaffQuickLookupLogs")]`) |
| `LookupViewOption` | `LookupViewOptions` | `LookupViewOptions` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("LookupViewOptions")`), `LookupViewOption.cs` (`[Table("LookupViewOptions")]`) |
| `ClassLessonPlan` | `ClassLessonPlans` | `ClassLessonPlans` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("ClassLessonPlans")`) |
| `ClassCurriculumDocument` | `ClassCurriculumDocuments` | `ClassCurriculumDocuments` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("ClassCurriculumDocuments")`) |
| `ClassCurriculumVersion` | `ClassCurriculumVersions` | `ClassCurriculumVersions` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("ClassCurriculumVersions")`) |
| `CloudMediaFile` | `CloudMediaFiles` | `CloudMediaFiles` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("CloudMediaFiles")`) |
| `AttendanceGradingConfig` | `AttendanceGradingConfigs` | `AttendanceGradingConfigs` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("AttendanceGradingConfigs")`) |
| `GradeAuditLog` | `GradeAuditLogs` | `AttendanceScoreAuditLogs` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("AttendanceScoreAuditLogs")`) |
| `InAppPopup` | `InAppPopups` | `InAppPopups` | ORM Confirmed | `ParishDbContext.cs` (`InAppPopup.cs` `[Table("InAppPopups")]`) |
| `InAppPopupBackgroundSchedule` | `InAppPopupBackgroundSchedules` | `InAppPopupBackgroundSchedules` | ORM Confirmed | `ParishDbContext.cs` (`InAppPopup.cs` `[Table("InAppPopupBackgroundSchedules")]`) |
| `AttendanceFormulaConfig` | `AttendanceFormulaConfigs` | `AttendanceFormulaConfigs` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("AttendanceFormulaConfigs")`; partial unique indexes cho `PARISH_SAMPLE` & `CLASS_CUSTOM`) |
| `StudentAttendanceScoreDetail` | `StudentAttendanceScoreDetails` | `StudentAttendanceScoreDetails` | ORM Confirmed | `ParishDbContext.cs` (`ToTable("StudentAttendanceScoreDetails")`; unique `(StudentId, AcademicYearId, Semester)` lưu chi tiết CC Đi học, CC Đi lễ CN, Cộng Lễ T5 & chỉnh tay) |

## C. Database Context Configuration
- Tất cả cấu hình Foreign Key, Index, Unique Constraint, Seed Data (`HasData`) và Default Values được khai báo theo chuẩn Fluent API trong phương thức `OnModelCreating` của lớp `ParishDbContext`.
- Từ phiên cập nhật `FEAT-P5-07` (`ParishDbContext.cs:321-381`), EF Core model bổ sung cấu hình cho `ClassCurriculumDocuments`, `ClassCurriculumVersions` và liên kết `CurriculumDocumentId` (`DeleteBehavior.SetNull`) trên `ClassLessonPlans`; dữ liệu mẫu có thể được khởi tạo bởi `WebApplicationExtensions.SeedSampleCurriculumData` (và script untracked `script/seed-curriculum-data.sql`).
- Từ phiên cập nhật `FEAT-P5-08` (`ParishDbContext.cs`), EF Core model bổ sung bảng `CloudMediaFiles` (`ISoftDelete`, 5 index tối ưu truy vấn theo `(Category, SyncStatus, CreatedAt)`, `(EntityName, EntityId)`, `ExternalFileId`, `(StorageProvider, SyncStatus)`, `IsDeleted`) cùng 6 khóa ngoại nullable (`DeleteBehavior.SetNull`) trên `ClassLessonDocuments.CloudFileId`, `ClassCurriculumDocuments.CloudFileId`, `ClassCurriculumVersions.CloudFileId`, `RoomIncidentReports.CloudImageFileId`, `Students.AvatarCloudFileId` và `Users.AvatarCloudFileId`. DDL tương ứng được đóng gói tại `script/20261123_CloudMediaFiles_GoogleDrive_FeatP5_08.sql`.
- **Lưu ý `NEEDS_VERIFICATION`:** Thư mục `ManagerStudentCaltholic/Migrations/` hiện rỗng (0 file migration được lưu trong Git), do đó cần kiểm tra thủ công trạng thái đồng bộ schema thực tế trên PostgreSQL cho các bảng/cột mới (đặc biệt là chạy `script/20261123_CloudMediaFiles_GoogleDrive_FeatP5_08.sql` trên môi trường đích).
