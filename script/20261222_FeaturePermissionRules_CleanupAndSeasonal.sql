-- =========================================================================================
-- UI CLEANUP & SEASONAL FEATURE VISIBILITY SCRIPT - PGADMIN POSTGRESQL COMPATIBLE
-- Ngày tạo: 2026-12-22
-- Nội dung:
--   1. Bảng "FeaturePermissionRules": Bổ sung cột hiển thị theo mùa
--      ("SeasonMode", "VisibleFromDate", "VisibleToDate").
--   2. Loại bỏ thẻ trùng chức năng "ACD_ATTENDANCE_DIRECT" và đánh lại SortOrder phân khu ACADEMIC.
--   3. Chuyển 3 thẻ công khai Phụ huynh (COM_LOOKUP, COM_REGISTRATION, COM_REG_STATUS) từ 'ALL' sang 'GUEST'.
--   4. Gán mặc định SeasonMode cho các tính năng định kỳ đầu/cuối năm học.
--   5. Cập nhật mô tả "GOV_SYSTEM_LOGS" bao gồm lối vào quản lý hàng đợi Hangfire.
-- Lưu ý: Script viết 100% chuẩn PostgreSQL / PL/pgSQL, idempotent, chạy trực tiếp trên pgAdmin Query Tool.
-- =========================================================================================

BEGIN;

-- -----------------------------------------------------------------------------------------
-- 1. BỔ SUNG CỘT HIỂN THỊ THEO MÙA CHO BẢNG "FeaturePermissionRules"
-- -----------------------------------------------------------------------------------------
ALTER TABLE "FeaturePermissionRules"
    ADD COLUMN IF NOT EXISTS "SeasonMode" VARCHAR(30) NOT NULL DEFAULT 'ALWAYS';

ALTER TABLE "FeaturePermissionRules"
    ADD COLUMN IF NOT EXISTS "VisibleFromDate" TIMESTAMP WITHOUT TIME ZONE NULL;

ALTER TABLE "FeaturePermissionRules"
    ADD COLUMN IF NOT EXISTS "VisibleToDate" TIMESTAMP WITHOUT TIME ZONE NULL;

-- -----------------------------------------------------------------------------------------
-- 2. XÓA THẺ TRÙNG "ACD_ATTENDANCE_DIRECT" & ĐÁNH LẠI THỨ TỰ PHÂN KHU ACADEMIC
-- -----------------------------------------------------------------------------------------
DELETE FROM "FeaturePermissionRules"
WHERE "FeatureCode" = 'ACD_ATTENDANCE_DIRECT';

UPDATE "FeaturePermissionRules"
SET "SortOrder" = CASE "FeatureCode"
    WHEN 'ACD_GRADEBOOK' THEN 1
    WHEN 'ACD_ATTENDANCE_SCORE_REVIEW' THEN 2
    WHEN 'ACD_STUDENTS' THEN 3
    WHEN 'ACD_CLASSES' THEN 4
    WHEN 'ACD_LESSON_PLANS' THEN 5
    WHEN 'ACD_FACILITIES' THEN 6
    ELSE "SortOrder"
END,
"UpdatedAt" = NOW()
WHERE "MasterCode" = 'ACADEMIC'
  AND "FeatureCode" IN (
      'ACD_GRADEBOOK',
      'ACD_ATTENDANCE_SCORE_REVIEW',
      'ACD_STUDENTS',
      'ACD_CLASSES',
      'ACD_LESSON_PLANS',
      'ACD_FACILITIES'
  );

-- -----------------------------------------------------------------------------------------
-- 3. CHUYỂN 3 THẺ CÔNG KHAI PHỤ HUYNH TỪ 'ALL' SANG 'GUEST' (NẾU CHƯA CẤU HÌNH THỦ CÔNG)
-- -----------------------------------------------------------------------------------------
UPDATE "FeaturePermissionRules"
SET "AllowedRolesCsv" = 'GUEST',
    "UpdatedAt" = NOW()
WHERE "FeatureCode" IN ('COM_LOOKUP', 'COM_REGISTRATION', 'COM_REG_STATUS')
  AND ("UpdatedBy" IS NULL OR TRIM("UpdatedBy") = '')
  AND UPPER(TRIM("AllowedRolesCsv")) = 'ALL';

-- -----------------------------------------------------------------------------------------
-- 4. GÁN CHẾ ĐỘ HIỂN THỊ THEO MÙA MẶC ĐỊNH CHO CÁC TÍNH NĂNG ĐỊNH KỲ
-- -----------------------------------------------------------------------------------------
UPDATE "FeaturePermissionRules"
SET "SeasonMode" = 'START_OF_YEAR',
    "UpdatedAt" = NOW()
WHERE "FeatureCode" IN ('COM_REGISTRATION', 'COM_REG_STATUS', 'SAC_ADMISSIONS')
  AND ("UpdatedBy" IS NULL OR TRIM("UpdatedBy") = '')
  AND (TRIM("SeasonMode") = '' OR UPPER(TRIM("SeasonMode")) = 'ALWAYS');

UPDATE "FeaturePermissionRules"
SET "SeasonMode" = 'END_OF_YEAR',
    "UpdatedAt" = NOW()
WHERE "FeatureCode" IN ('SAC_PROMOTION', 'GOV_ROTATION')
  AND ("UpdatedBy" IS NULL OR TRIM("UpdatedBy") = '')
  AND (TRIM("SeasonMode") = '' OR UPPER(TRIM("SeasonMode")) = 'ALWAYS');

-- -----------------------------------------------------------------------------------------
-- 5. CẬP NHẬT MÔ TẢ "GOV_SYSTEM_LOGS" (GOM LỐI VÀO HANGFIRE)
-- -----------------------------------------------------------------------------------------
UPDATE "FeaturePermissionRules"
SET "Description" = 'Giám sát kết nối PostgreSQL/Redis, hàng đợi Hangfire, tra cứu Audit Log và lỗi hệ thống',
    "UpdatedAt" = NOW()
WHERE "FeatureCode" = 'GOV_SYSTEM_LOGS'
  AND "Description" IS DISTINCT FROM 'Giám sát kết nối PostgreSQL/Redis, hàng đợi Hangfire, tra cứu Audit Log và lỗi hệ thống';

COMMIT;
