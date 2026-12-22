-- ============================================================================
-- PERF-06: Chuẩn hóa StudentCode chữ hoa và đảm bảo B-tree index chuẩn
-- Tương thích: PostgreSQL (chạy trực tiếp trên pgAdmin Query Tool)
-- Idempotent: Có thể chạy lại nhiều lần an toàn
-- Ngày tạo: 2026-12-22
-- ============================================================================

UPDATE "Students"
SET "StudentCode" = UPPER(TRIM("StudentCode"))
WHERE "StudentCode" IS NOT NULL
  AND "StudentCode" <> UPPER(TRIM("StudentCode"));

CREATE INDEX IF NOT EXISTS "IX_Students_StudentCode"
    ON "Students" ("StudentCode");
