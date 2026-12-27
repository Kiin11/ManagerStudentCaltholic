-- ==============================================================================
-- Script: 20261227_Performance_Indexes_PgTrgm_Optimization.sql
-- Mục đích: Bổ sung các chỉ mục hiệu năng (GIN pg_trgm & B-Tree composite/functional)
--           cho PostgreSQL giúp tăng tốc truy vấn tìm kiếm (.ToLower().Contains),
--           tổng hợp Dashboard/Điểm danh, phân quyền ClassTeachers & tra cứu Bí tích.
-- Tương thích: 100% chạy trực tiếp trên pgAdmin Query Tool (PostgreSQL 14+), idempotent.
-- ==============================================================================

-- 1. Kích hoạt extension pg_trgm (hỗ trợ index cho LIKE '%keyword%' không phân biệt hoa thường)
CREATE EXTENSION IF NOT EXISTS pg_trgm;

-- 2. Chỉ mục GIN trigram cho bảng Students (tăng tốc tìm kiếm theo Tên, Tên Thánh, Mã HS, SĐT)
CREATE INDEX IF NOT EXISTS "IX_Students_StudentCode_Lower_Trgm"
    ON "Students" USING gin (lower("StudentCode") gin_trgm_ops)
    WHERE "IsDeleted" = false;

CREATE INDEX IF NOT EXISTS "IX_Students_FirstName_Lower_Trgm"
    ON "Students" USING gin (lower("FirstName") gin_trgm_ops)
    WHERE "IsDeleted" = false;

CREATE INDEX IF NOT EXISTS "IX_Students_LastName_Lower_Trgm"
    ON "Students" USING gin (lower("LastName") gin_trgm_ops)
    WHERE "IsDeleted" = false;

CREATE INDEX IF NOT EXISTS "IX_Students_ChristianName_Lower_Trgm"
    ON "Students" USING gin (lower("ChristianName") gin_trgm_ops)
    WHERE "IsDeleted" = false;

-- 3. Chỉ mục functional lower() cho Users & StudentCodeHistories (tránh Seq Scan do .ToLower())
CREATE INDEX IF NOT EXISTS "IX_Users_Username_Lower"
    ON "Users" (lower("Username"));

CREATE INDEX IF NOT EXISTS "IX_Users_Email_Lower"
    ON "Users" (lower("Email"))
    WHERE "Email" IS NOT NULL;

CREATE INDEX IF NOT EXISTS "IX_StudentCodeHistories_OriginalCode_Lower_Trgm"
    ON "StudentCodeHistories" USING gin (lower("OriginalCode") gin_trgm_ops);

CREATE INDEX IF NOT EXISTS "IX_StudentCodeHistories_ArchivedYearCode_Lower_Trgm"
    ON "StudentCodeHistories" USING gin (lower("ArchivedYearCode") gin_trgm_ops);

-- 4. Chỉ mục composite cho ClassTeachers (tăng tốc kiểm tra quyền QR/Sổ điểm theo UserId + AcademicYearId + ClassRoomId)
CREATE INDEX IF NOT EXISTS "IX_ClassTeachers_User_Year_Class_Role"
    ON "ClassTeachers" ("UserId", "AcademicYearId", "ClassRoomId", "RoleInClass")
    WHERE "UserId" IS NOT NULL;

-- 5. Chỉ mục composite cho Enrollments & Attendances (tăng tốc SQL GroupBy Dashboard, Grades, PrintReports)
CREATE INDEX IF NOT EXISTS "IX_Enrollments_ClassRoom_Active"
    ON "Enrollments" ("ClassRoomId", "StudentId")
    WHERE "IsDeleted" = false;

CREATE INDEX IF NOT EXISTS "IX_Attendances_Enrollment_DayOfWeek_Date"
    ON "Attendances" ("EnrollmentId", "DayOfWeek", "AttendanceDate");

-- 6. Chỉ mục partial cho các bộ đếm trạng thái PENDING (Dashboard, Home, Absence, Facilities)
CREATE INDEX IF NOT EXISTS "IX_AbsenceRequests_Pending_Enrollment"
    ON "AbsenceRequests" ("EnrollmentId")
    WHERE "Status" = 'PENDING';

CREATE INDEX IF NOT EXISTS "IX_RoomIncidentReports_ActiveStatus"
    ON "RoomIncidentReports" ("Status")
    WHERE "Status" NOT IN ('RESOLVED', 'CANCELLED');

-- 7. Cập nhật thống kê bộ tối ưu truy vấn PostgreSQL
ANALYZE "Students";
ANALYZE "Enrollments";
ANALYZE "Attendances";
ANALYZE "ClassTeachers";
ANALYZE "Users";
ANALYZE "StudentCodeHistories";
