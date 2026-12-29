-- =========================================================================================
-- FEAT-P6-02 MIGRATION & SEED SCRIPT - PGADMIN POSTGRESQL COMPATIBLE
-- Ngày tạo: 2026-12-08
-- Mục đích:
--   1. Tạo chỉ mục & ràng buộc chống trùng lặp cho cột điểm Chuyên cần ("ScoreType" = 'ATTENDANCE')
--      trên bảng "GradeConfigurations".
--   2. Tự động khởi tạo cột điểm "Chuyên cần" theo từng Học kỳ (HK1 = 1, HK2 = 2) cho Niên khóa
--      hiện hành (hoặc Niên khóa chỉ định), hỗ trợ 2 chế độ:
--        - 'PER_CLASS'  (Mặc định): Tạo riêng từng lớp đang hoạt động để mỗi lớp tùy biến Hệ số (1/2/3).
--        - 'GLOBAL_ALL'           : Tạo 1 cột dùng chung toàn niên khóa ("GradeLevel" = 'ALL', "ClassRoomId" IS NULL).
--   3. Tạo bảng "AttendanceGradingConfigs" lưu khung thời gian học kỳ (UTC+7) & JSON công thức kết hợp.
--   4. Tạo bảng "AttendanceScoreAuditLogs" lưu vết kiểm toán khi GLV Chủ nhiệm chốt điểm Chuyên cần từ Bước 5.
--   5. Đồng bộ idempotent nút chức năng "ACD_ATTENDANCE_SCORE_REVIEW" vào bảng "FeaturePermissionRules".
--
-- Lưu ý vận hành:
--   - Script viết 100% chuẩn PostgreSQL / PL/pgSQL, idempotent, chạy trực tiếp được trên pgAdmin Query Tool
--     (không sử dụng meta-command của psql CLI).
--   - Nếu ứng dụng đang chạy kèm Redis Cache (ParishQLGL:grade_configs:*), cần xóa cache grade_configs
--     hoặc đợi hết TTL 3 giờ để Sổ điểm (/Grades) hiển thị ngay cột Chuyên cần mới tạo.
-- =========================================================================================

BEGIN;

-- -----------------------------------------------------------------------------------------
-- 1. INDEX & RÀNG BUỘC CHỐNG TRÙNG CỘT ĐIỂM CHUYÊN CẦN TRÊN "GradeConfigurations"
-- -----------------------------------------------------------------------------------------
CREATE INDEX IF NOT EXISTS "IX_GradeConfigurations_Year_Class_Semester_ScoreType"
    ON "GradeConfigurations" ("AcademicYearId", "ClassRoomId", "Semester", "ScoreType");

CREATE UNIQUE INDEX IF NOT EXISTS "UX_GradeConfigurations_Attendance_PerClass"
    ON "GradeConfigurations" ("AcademicYearId", "Semester", "ClassRoomId")
    WHERE "ScoreType" = 'ATTENDANCE' AND "ClassRoomId" IS NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS "UX_GradeConfigurations_Attendance_Global"
    ON "GradeConfigurations" ("AcademicYearId", "Semester", "GradeLevel")
    WHERE "ScoreType" = 'ATTENDANCE' AND "ClassRoomId" IS NULL;

-- -----------------------------------------------------------------------------------------
-- 2. KHỞI TẠO CỘT ĐIỂM CHUYÊN CẦN THEO HỌC KỲ (HK1 & HK2) - IDEMPOTENT
-- -----------------------------------------------------------------------------------------
DO $$
DECLARE
    -- =====================================================================================
    -- THAM SỐ CẤU HÌNH (Chỉnh sửa trực tiếp tại đây trước khi chạy trên pgAdmin nếu cần)
    -- =====================================================================================
    v_academic_year_id  INTEGER := NULL;          -- NULL = Tự động lấy Niên khóa hiện hành ("IsCurrent" = TRUE)
    v_semesters         INTEGER[] := ARRAY[1, 2]; -- Danh sách học kỳ cần tạo: ARRAY[1, 2] (HK1 & HK2), ARRAY[1] hoặc ARRAY[2]
    v_scope_mode        TEXT := 'PER_CLASS';      -- 'PER_CLASS' (riêng từng lớp - khuyến nghị) | 'GLOBAL_ALL' (dùng chung toàn niên khóa)
    v_default_weight    INTEGER := 1;             -- Hệ số trọng số mặc định của cột Chuyên cần (1, 2 hoặc 3)
    v_display_name      TEXT := 'Chuyên cần';     -- Tên hiển thị trên Sổ điểm (/Grades)
    -- =====================================================================================

    v_year_name         TEXT;
    v_sem               INTEGER;
    v_next_col_index    INTEGER;
    v_inserted_count    INTEGER := 0;
    v_class_rec         RECORD;
BEGIN
    -- Kiểm tra hợp lệ tham số đầu vào
    IF v_default_weight NOT BETWEEN 1 AND 5 THEN
        RAISE EXCEPTION 'Tham số v_default_weight (%) không hợp lệ. Chỉ chấp nhận từ 1 đến 5.', v_default_weight;
    END IF;

    IF v_scope_mode NOT IN ('PER_CLASS', 'GLOBAL_ALL') THEN
        RAISE EXCEPTION 'Tham số v_scope_mode (%) không hợp lệ. Chỉ chấp nhận PER_CLASS hoặc GLOBAL_ALL.', v_scope_mode;
    END IF;

    -- Xác định Niên khóa mục tiêu
    IF v_academic_year_id IS NULL THEN
        SELECT "Id", "Name"
        INTO v_academic_year_id, v_year_name
        FROM "AcademicYears"
        WHERE "IsCurrent" = TRUE
        ORDER BY "Id" DESC
        LIMIT 1;
    ELSE
        SELECT "Id", "Name"
        INTO v_academic_year_id, v_year_name
        FROM "AcademicYears"
        WHERE "Id" = v_academic_year_id;
    END IF;

    IF v_academic_year_id IS NULL THEN
        RAISE EXCEPTION 'Không tìm thấy Niên khóa hợp lệ trong bảng "AcademicYears". Hãy kiểm tra lại cờ "IsCurrent" hoặc gán v_academic_year_id.';
    END IF;

    FOREACH v_sem IN ARRAY v_semesters
    LOOP
        IF v_sem NOT IN (1, 2) THEN
            RAISE EXCEPTION 'Học kỳ (%) không hợp lệ. Chỉ hỗ trợ 1 (Học kỳ 1) hoặc 2 (Học kỳ 2).', v_sem;
        END IF;

        IF v_scope_mode = 'GLOBAL_ALL' THEN
            -- Chế độ dùng chung toàn niên khóa (GradeLevel = 'ALL', ClassRoomId = NULL)
            IF NOT EXISTS (
                SELECT 1
                FROM "GradeConfigurations" g
                WHERE g."AcademicYearId" = v_academic_year_id
                  AND g."Semester" = v_sem
                  AND g."ScoreType" = 'ATTENDANCE'
                  AND g."ClassRoomId" IS NULL
                  AND g."GradeLevel" = 'ALL'
            ) THEN
                SELECT COALESCE(MAX(g."ColumnIndex"), 0) + 1
                INTO v_next_col_index
                FROM "GradeConfigurations" g
                WHERE g."AcademicYearId" = v_academic_year_id
                  AND g."Semester" = v_sem
                  AND g."ClassRoomId" IS NULL;

                INSERT INTO "GradeConfigurations" (
                    "AcademicYearId",
                    "GradeLevel",
                    "ClassRoomId",
                    "Semester",
                    "ScoreType",
                    "DisplayName",
                    "WeightFactor",
                    "ColumnIndex",
                    "IsSacramentExam",
                    "IsRequired",
                    "CreatedAt"
                )
                VALUES (
                    v_academic_year_id,
                    'ALL',
                    NULL,
                    v_sem,
                    'ATTENDANCE',
                    v_display_name,
                    v_default_weight,
                    v_next_col_index,
                    FALSE,
                    TRUE,
                    NOW()
                );

                v_inserted_count := v_inserted_count + 1;
            END IF;
        ELSE
            -- Chế độ PER_CLASS: Tạo cột Chuyên cần độc lập cho từng lớp chưa bị xóa mềm
            FOR v_class_rec IN
                SELECT c."Id", c."Name", c."GradeLevel"
                FROM "Classes" c
                WHERE c."AcademicYearId" = v_academic_year_id
                  AND c."IsDeleted" = FALSE
                ORDER BY c."GradeLevel", c."Name"
            LOOP
                -- Bỏ qua nếu lớp đã có cột Chuyên cần (riêng lớp HOẶC kế thừa cột dùng chung toàn niên khóa/khối)
                IF NOT EXISTS (
                    SELECT 1
                    FROM "GradeConfigurations" g
                    WHERE g."AcademicYearId" = v_academic_year_id
                      AND g."Semester" = v_sem
                      AND g."ScoreType" = 'ATTENDANCE'
                      AND (
                          g."ClassRoomId" = v_class_rec."Id"
                          OR (
                              g."ClassRoomId" IS NULL
                              AND (g."GradeLevel" = 'ALL' OR g."GradeLevel" = v_class_rec."GradeLevel")
                          )
                      )
                ) THEN
                    SELECT COALESCE(MAX(g."ColumnIndex"), 0) + 1
                    INTO v_next_col_index
                    FROM "GradeConfigurations" g
                    WHERE g."AcademicYearId" = v_academic_year_id
                      AND g."Semester" = v_sem
                      AND (g."GradeLevel" = 'ALL' OR g."GradeLevel" = v_class_rec."GradeLevel")
                      AND (g."ClassRoomId" IS NULL OR g."ClassRoomId" = v_class_rec."Id");

                    INSERT INTO "GradeConfigurations" (
                        "AcademicYearId",
                        "GradeLevel",
                        "ClassRoomId",
                        "Semester",
                        "ScoreType",
                        "DisplayName",
                        "WeightFactor",
                        "ColumnIndex",
                        "IsSacramentExam",
                        "IsRequired",
                        "CreatedAt"
                    )
                    VALUES (
                        v_academic_year_id,
                        v_class_rec."GradeLevel",
                        v_class_rec."Id",
                        v_sem,
                        'ATTENDANCE',
                        v_display_name,
                        v_default_weight,
                        v_next_col_index,
                        FALSE,
                        TRUE,
                        NOW()
                    );

                    v_inserted_count := v_inserted_count + 1;
                END IF;
            END LOOP;
        END IF;
    END LOOP;

    RAISE NOTICE '[FEAT-P6-02] Niên khóa "%" (Id=%) | Chế độ: % | Đã khởi tạo mới % cột điểm Chuyên cần.',
        v_year_name, v_academic_year_id, v_scope_mode, v_inserted_count;
END $$;

-- -----------------------------------------------------------------------------------------
-- 3. TẠO BẢNG "AttendanceGradingConfigs" (KHUNG THỜI GIAN UTC+7 & CÔNG THỨC KẾT HỢP - TASK-ATT-03)
-- -----------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS "AttendanceGradingConfigs" (
    "Id"              BIGINT GENERATED BY DEFAULT AS IDENTITY,
    "AcademicYearId"  INTEGER NOT NULL,
    "ClassRoomId"     INTEGER NOT NULL,
    "Semester"        INTEGER NOT NULL,
    "FromDate"        DATE NOT NULL,
    "ToDate"          DATE NOT NULL,
    "FormulaJson"     JSONB NOT NULL DEFAULT '{}'::jsonb,
    "UpdatedByUserId" BIGINT NULL,
    "UpdatedBy"       VARCHAR(100) NULL,
    "CreatedAt"       TIMESTAMP WITHOUT TIME ZONE NOT NULL DEFAULT NOW(),
    "UpdatedAt"       TIMESTAMP WITHOUT TIME ZONE NOT NULL DEFAULT NOW(),
    CONSTRAINT "PK_AttendanceGradingConfigs" PRIMARY KEY ("Id"),
    CONSTRAINT "CK_AttendanceGradingConfigs_Semester" CHECK ("Semester" IN (1, 2)),
    CONSTRAINT "CK_AttendanceGradingConfigs_DateRange" CHECK ("FromDate" <= "ToDate")
);

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_AttendanceGradingConfigs_AcademicYears_AcademicYearId'
    ) THEN
        ALTER TABLE "AttendanceGradingConfigs"
            ADD CONSTRAINT "FK_AttendanceGradingConfigs_AcademicYears_AcademicYearId"
            FOREIGN KEY ("AcademicYearId")
            REFERENCES "AcademicYears"("Id")
            ON DELETE CASCADE;
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_AttendanceGradingConfigs_Classes_ClassRoomId'
    ) THEN
        ALTER TABLE "AttendanceGradingConfigs"
            ADD CONSTRAINT "FK_AttendanceGradingConfigs_Classes_ClassRoomId"
            FOREIGN KEY ("ClassRoomId")
            REFERENCES "Classes"("Id")
            ON DELETE CASCADE;
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_AttendanceGradingConfigs_Users_UpdatedByUserId'
    ) THEN
        ALTER TABLE "AttendanceGradingConfigs"
            ADD CONSTRAINT "FK_AttendanceGradingConfigs_Users_UpdatedByUserId"
            FOREIGN KEY ("UpdatedByUserId")
            REFERENCES "Users"("Id")
            ON DELETE SET NULL;
    END IF;
END $$;

CREATE UNIQUE INDEX IF NOT EXISTS "UX_AttendanceGradingConfigs_Year_Class_Semester"
    ON "AttendanceGradingConfigs" ("AcademicYearId", "ClassRoomId", "Semester");

CREATE INDEX IF NOT EXISTS "IX_AttendanceGradingConfigs_ClassRoomId"
    ON "AttendanceGradingConfigs" ("ClassRoomId");

-- -----------------------------------------------------------------------------------------
-- 4. TẠO BẢNG "AttendanceScoreAuditLogs" (NHẬT KÝ KIỂM TOÁN CHỐT ĐIỂM CHUYÊN CẦN - TASK-ATT-07)
--    (Tách riêng khỏi bảng "GradeAuditLogs" cũ nếu đã tồn tại trên DB để tránh xung đột schema)
-- -----------------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS "AttendanceScoreAuditLogs" (
    "Id"                   BIGINT GENERATED BY DEFAULT AS IDENTITY,
    "GradeRecordId"        BIGINT NULL,
    "EnrollmentId"         BIGINT NOT NULL,
    "GradeConfigurationId" INTEGER NOT NULL,
    "OldScore"             NUMERIC(4, 2) NULL,
    "SuggestedScore"       NUMERIC(4, 2) NULL,
    "FinalScore"           NUMERIC(4, 2) NOT NULL,
    "IsManualOverride"     BOOLEAN NOT NULL DEFAULT FALSE,
    "ManualNote"           VARCHAR(255) NULL,
    "BreakdownSummary"     VARCHAR(500) NULL,
    "FormulaSnapshotJson"  JSONB NULL,
    "ActionSource"         VARCHAR(40) NOT NULL DEFAULT 'STEP5_REAL',
    "UpdatedByUserId"      BIGINT NULL,
    "UpdatedBy"            VARCHAR(100) NOT NULL DEFAULT 'SYSTEM',
    "IpAddress"            VARCHAR(45) NULL,
    "CreatedAt"            TIMESTAMP WITHOUT TIME ZONE NOT NULL DEFAULT NOW(),
    CONSTRAINT "PK_AttendanceScoreAuditLogs" PRIMARY KEY ("Id"),
    CONSTRAINT "CK_AttendanceScoreAuditLogs_FinalScore_Range" CHECK ("FinalScore" >= 0.00 AND "FinalScore" <= 10.00)
);

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_AttendanceScoreAuditLogs_GradeRecords_GradeRecordId'
    ) THEN
        ALTER TABLE "AttendanceScoreAuditLogs"
            ADD CONSTRAINT "FK_AttendanceScoreAuditLogs_GradeRecords_GradeRecordId"
            FOREIGN KEY ("GradeRecordId")
            REFERENCES "GradeRecords"("Id")
            ON DELETE SET NULL;
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_AttendanceScoreAuditLogs_Enrollments_EnrollmentId'
    ) THEN
        ALTER TABLE "AttendanceScoreAuditLogs"
            ADD CONSTRAINT "FK_AttendanceScoreAuditLogs_Enrollments_EnrollmentId"
            FOREIGN KEY ("EnrollmentId")
            REFERENCES "Enrollments"("Id")
            ON DELETE CASCADE;
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_AttendanceScoreAuditLogs_GradeConfigurations_GradeConfigId'
    ) THEN
        ALTER TABLE "AttendanceScoreAuditLogs"
            ADD CONSTRAINT "FK_AttendanceScoreAuditLogs_GradeConfigurations_GradeConfigId"
            FOREIGN KEY ("GradeConfigurationId")
            REFERENCES "GradeConfigurations"("Id")
            ON DELETE CASCADE;
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_AttendanceScoreAuditLogs_Users_UpdatedByUserId'
    ) THEN
        ALTER TABLE "AttendanceScoreAuditLogs"
            ADD CONSTRAINT "FK_AttendanceScoreAuditLogs_Users_UpdatedByUserId"
            FOREIGN KEY ("UpdatedByUserId")
            REFERENCES "Users"("Id")
            ON DELETE SET NULL;
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS "IX_AttendanceScoreAuditLogs_Enrollment_Config_CreatedAt"
    ON "AttendanceScoreAuditLogs" ("EnrollmentId", "GradeConfigurationId", "CreatedAt" DESC);

CREATE INDEX IF NOT EXISTS "IX_AttendanceScoreAuditLogs_GradeRecordId"
    ON "AttendanceScoreAuditLogs" ("GradeRecordId");

CREATE INDEX IF NOT EXISTS "IX_AttendanceScoreAuditLogs_CreatedAt"
    ON "AttendanceScoreAuditLogs" ("CreatedAt" DESC);

-- -----------------------------------------------------------------------------------------
-- 5. ĐỒNG BỘ NÚT CHỨC NĂNG TRÊN TASKBAR ("FeaturePermissionRules") - IDEMPOTENT
--    Lưu ý: Backend tiếp tục kiểm tra chặt ClassTeachers.RoleInClass = 'HEAD' cho Teacher.
-- -----------------------------------------------------------------------------------------
INSERT INTO "FeaturePermissionRules" (
    "FeatureCode",
    "MasterCode",
    "DisplayName",
    "Description",
    "IconClass",
    "TargetUrl",
    "BadgeColor",
    "AllowedRolesCsv",
    "SacramentClassesOnly",
    "SpecificClassIdsCsv",
    "SortOrder",
    "IsEnabled",
    "UpdatedBy",
    "UpdatedAt"
)
VALUES (
    'ACD_ATTENDANCE_SCORE_REVIEW',
    'ACADEMIC',
    'Xem Xét Điểm Chuyên Cần',
    'Tổng hợp chuyên cần học kỳ, gợi ý công thức kết hợp, chạy thử Dry-run Redis và chốt điểm vào Sổ điểm',
    'bi-clipboard-check-fill',
    '/Grades/AttendanceScoreReview',
    'warning',
    'Admin,Teacher',
    FALSE,
    NULL,
    2,
    TRUE,
    'MIGRATION_SCRIPT',
    NOW()
)
ON CONFLICT ("FeatureCode") DO NOTHING;

COMMIT;

-- -----------------------------------------------------------------------------------------
-- 6. TRUY VẤN KIỂM CHỨNG KẾT QUẢ SAU KHI CHẠY TRÊN PGADMIN
-- -----------------------------------------------------------------------------------------
SELECT
    ay."Name"           AS "NienKhoa",
    g."Semester"        AS "HocKy",
    g."GradeLevel"      AS "Khoi",
    COALESCE(c."Name", '[TOÀN NIÊN KHÓA]') AS "LopHoc",
    g."ScoreType"       AS "MaLoaiCot",
    g."DisplayName"     AS "TenCotDiem",
    g."WeightFactor"    AS "HeSo",
    g."ColumnIndex"     AS "ThuTuCot",
    g."IsRequired"      AS "BatBuoc"
FROM "GradeConfigurations" g
INNER JOIN "AcademicYears" ay ON ay."Id" = g."AcademicYearId"
LEFT JOIN "Classes" c ON c."Id" = g."ClassRoomId"
WHERE g."ScoreType" = 'ATTENDANCE'
ORDER BY ay."Id" DESC, g."Semester" ASC, g."GradeLevel" ASC, c."Name" ASC NULLS FIRST;
