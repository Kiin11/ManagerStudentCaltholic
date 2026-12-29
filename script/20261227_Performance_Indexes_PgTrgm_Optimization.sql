-- ==============================================================================
-- Script: 20261227_Performance_Indexes_PgTrgm_Optimization.sql
-- Mục đích: Bổ sung các chỉ mục hiệu năng (GIN pg_trgm & B-Tree composite/functional)
--           cho PostgreSQL giúp tăng tốc truy vấn tìm kiếm (.ToLower().Contains),
--           tổng hợp Dashboard/Điểm danh, phân quyền ClassTeachers & tra cứu Bí tích.
-- Tương thích: 100% chạy trực tiếp trên pgAdmin Query Tool (PostgreSQL 14+ & Azure Flexible Server),
--              idempotent. Nếu Azure PostgreSQL chưa allow-list "pg_trgm" trong azure.extensions,
--              script sẽ tự fallback sang B-Tree pattern_ops và vẫn tạo đủ toàn bộ B-Tree index khác.
-- ==============================================================================

-- 1 & 2. Kích hoạt pg_trgm (nếu được phép) và tạo GIN trigram index; tự fallback an toàn trên Azure PostgreSQL
DO $$
DECLARE
    v_has_pg_trgm boolean := false;
BEGIN
    BEGIN
        EXECUTE 'CREATE EXTENSION IF NOT EXISTS pg_trgm';
        v_has_pg_trgm := true;
    EXCEPTION
        WHEN feature_not_supported OR insufficient_privilege THEN
            v_has_pg_trgm := false;
            RAISE NOTICE 'Bo qua pg_trgm vi chua duoc allow-list trong Azure Portal (Server parameters -> azure.extensions -> chon PG_TRGM). Script tiep tuc tao toan bo B-Tree index con lai.';
    END;

    IF v_has_pg_trgm THEN
        -- Chỉ mục GIN trigram cho bảng Students & StudentCodeHistories (tăng tốc LIKE '%keyword%')
        EXECUTE 'CREATE INDEX IF NOT EXISTS "IX_Students_StudentCode_Lower_Trgm"
                 ON "Students" USING gin (lower("StudentCode") gin_trgm_ops)
                 WHERE "IsDeleted" = false';

        EXECUTE 'CREATE INDEX IF NOT EXISTS "IX_Students_FirstName_Lower_Trgm"
                 ON "Students" USING gin (lower("FirstName") gin_trgm_ops)
                 WHERE "IsDeleted" = false';

        EXECUTE 'CREATE INDEX IF NOT EXISTS "IX_Students_LastName_Lower_Trgm"
                 ON "Students" USING gin (lower("LastName") gin_trgm_ops)
                 WHERE "IsDeleted" = false';

        EXECUTE 'CREATE INDEX IF NOT EXISTS "IX_Students_ChristianName_Lower_Trgm"
                 ON "Students" USING gin (lower("ChristianName") gin_trgm_ops)
                 WHERE "IsDeleted" = false';

        EXECUTE 'CREATE INDEX IF NOT EXISTS "IX_StudentCodeHistories_OriginalCode_Lower_Trgm"
                 ON "StudentCodeHistories" USING gin (lower("OriginalCode") gin_trgm_ops)';

        EXECUTE 'CREATE INDEX IF NOT EXISTS "IX_StudentCodeHistories_ArchivedYearCode_Lower_Trgm"
                 ON "StudentCodeHistories" USING gin (lower("ArchivedYearCode") gin_trgm_ops)';
    ELSE
        -- Fallback B-Tree text_pattern_ops (tăng tốc tìm kiếm theo đầu mã / tiền tố LIKE 'prefix%' không cần pg_trgm)
        EXECUTE 'CREATE INDEX IF NOT EXISTS "IX_Students_StudentCode_Lower_Prefix"
                 ON "Students" (lower("StudentCode") text_pattern_ops)
                 WHERE "IsDeleted" = false';

        EXECUTE 'CREATE INDEX IF NOT EXISTS "IX_StudentCodeHistories_OriginalCode_Lower_Prefix"
                 ON "StudentCodeHistories" (lower("OriginalCode") text_pattern_ops)';

        EXECUTE 'CREATE INDEX IF NOT EXISTS "IX_StudentCodeHistories_ArchivedYearCode_Lower_Prefix"
                 ON "StudentCodeHistories" (lower("ArchivedYearCode") text_pattern_ops)';
    END IF;
END $$;

-- 3. Chỉ mục functional lower() cho Users (tránh Seq Scan do .ToLower())
CREATE INDEX IF NOT EXISTS "IX_Users_Username_Lower"
    ON "Users" (lower("Username"));

CREATE INDEX IF NOT EXISTS "IX_Users_Email_Lower"
    ON "Users" (lower("Email"))
    WHERE "Email" IS NOT NULL;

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
