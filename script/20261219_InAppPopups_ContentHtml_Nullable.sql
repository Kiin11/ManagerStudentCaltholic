-- =========================================================================================
-- FEAT-EVT-POPUP MIGRATION SCRIPT - PGADMIN POSTGRESQL COMPATIBLE
-- Ngày tạo: 2026-12-19
-- Mục đích:
--   Cho phép cột "ContentHtml" trên bảng "InAppPopups" nhận NULL để hỗ trợ chế độ
--   chỉ hiển thị ảnh Banner (không bắt buộc nhập nội dung văn bản/HTML).
--
-- Lưu ý vận hành:
--   - Script viết 100% chuẩn PostgreSQL, idempotent, chạy trực tiếp được trên pgAdmin Query Tool.
-- =========================================================================================

BEGIN;

ALTER TABLE "InAppPopups"
    ALTER COLUMN "ContentHtml" DROP NOT NULL;

COMMIT;
