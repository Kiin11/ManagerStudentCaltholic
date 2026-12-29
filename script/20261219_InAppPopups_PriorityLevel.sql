-- =========================================================================================
-- FEAT-EVT-POPUP MIGRATION SCRIPT - PGADMIN POSTGRESQL COMPATIBLE
-- Ngày tạo: 2026-12-19
-- Mục đích:
--   Bổ sung cột cấp độ ưu tiên hiển thị "PriorityLevel" trên bảng "InAppPopups"
--   (CRITICAL -> HIGH -> MEDIUM -> LOW, mặc định 'MEDIUM').
--
-- Lưu ý vận hành:
--   - Script viết 100% chuẩn PostgreSQL, idempotent, chạy trực tiếp được trên pgAdmin Query Tool.
--   - Sau khi chạy script, có thể xóa Redis key 'ParishQLGL:system:active_popup_config' (hoặc đợi TTL 60 phút).
-- =========================================================================================

BEGIN;

ALTER TABLE "InAppPopups"
    ADD COLUMN IF NOT EXISTS "PriorityLevel" VARCHAR(20) NOT NULL DEFAULT 'MEDIUM';

CREATE INDEX IF NOT EXISTS "IX_InAppPopups_PriorityLevel"
    ON "InAppPopups" ("PriorityLevel");

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conname = 'CK_InAppPopups_PriorityLevel'
    ) THEN
        ALTER TABLE "InAppPopups"
            ADD CONSTRAINT "CK_InAppPopups_PriorityLevel"
            CHECK ("PriorityLevel" IN ('CRITICAL', 'HIGH', 'MEDIUM', 'LOW'));
    END IF;
END $$;

COMMIT;
