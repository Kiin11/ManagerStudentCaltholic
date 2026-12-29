-- ============================================================================
-- File: 20261227_Fix_Enrollment_Unique_Index_And_Constraints.sql
-- Purpose:
--   1. INV-D1: Enforce true uniqueness of active Enrollments per
--      (StudentId, AcademicYearId) WHERE "IsDeleted" = false.
--   2. INV-D3: Enforce ScopeType <-> ClassId bijection on AttendanceFormulaConfigs.
-- Execution: Compatible 100% with pgAdmin Query Tool (PostgreSQL, idempotent).
-- ============================================================================

DO $$
DECLARE
    v_dedup_count integer := 0;
BEGIN
    -- 1. Soft-delete any historical duplicate active enrollments in the same
    --    (StudentId, AcademicYearId), keeping the latest record (highest "Id").
    WITH ranked_enrollments AS (
        SELECT
            "Id",
            ROW_NUMBER() OVER (
                PARTITION BY "StudentId", "AcademicYearId"
                ORDER BY "EnrolledAt" DESC, "Id" DESC
            ) AS rn
        FROM "Enrollments"
        WHERE "IsDeleted" = false
    )
    UPDATE "Enrollments" e
    SET "IsDeleted" = true,
        "DeletedAt" = COALESCE(e."DeletedAt", NOW())
    FROM ranked_enrollments r
    WHERE e."Id" = r."Id"
      AND r.rn > 1;

    GET DIAGNOSTICS v_dedup_count = ROW_COUNT;
    RAISE NOTICE 'INV-D1: Soft-deleted % duplicate active enrollment row(s).', v_dedup_count;

    -- 2. Replace old unique index on (StudentId, ClassRoomId) with a non-unique lookup index.
    IF EXISTS (
        SELECT 1
        FROM pg_indexes
        WHERE schemaname = current_schema()
          AND tablename = 'Enrollments'
          AND indexname = 'IX_Enrollments_StudentId_ClassRoomId'
    ) THEN
        EXECUTE 'DROP INDEX IF EXISTS "IX_Enrollments_StudentId_ClassRoomId"';
    END IF;

    EXECUTE 'CREATE INDEX IF NOT EXISTS "IX_Enrollments_StudentId_ClassRoomId"
             ON "Enrollments" ("StudentId", "ClassRoomId")';

    -- 3. Create filtered unique index enforcing <= 1 active enrollment per student per academic year.
    EXECUTE 'CREATE UNIQUE INDEX IF NOT EXISTS "UX_Enrollments_StudentId_AcademicYearId_Active"
             ON "Enrollments" ("StudentId", "AcademicYearId")
             WHERE "IsDeleted" = false';

    -- 4. INV-D3: Enforce ScopeType <-> ClassId bijection on AttendanceFormulaConfigs (if table exists).
    IF EXISTS (
        SELECT 1
        FROM information_schema.tables
        WHERE table_schema = current_schema()
          AND table_name = 'AttendanceFormulaConfigs'
    ) THEN
        IF NOT EXISTS (
            SELECT 1
            FROM pg_constraint
            WHERE conname = 'CK_AttendanceFormulaConfigs_ScopeType_ClassId'
        ) THEN
            EXECUTE 'ALTER TABLE "AttendanceFormulaConfigs"
                     ADD CONSTRAINT "CK_AttendanceFormulaConfigs_ScopeType_ClassId"
                     CHECK (
                         ("ScopeType" = ''PARISH_SAMPLE'' AND "ClassId" IS NULL)
                         OR
                         ("ScopeType" = ''CLASS_CUSTOM'' AND "ClassId" IS NOT NULL)
                     ) NOT VALID';
        END IF;
    END IF;
END $$;
