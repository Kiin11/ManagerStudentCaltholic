-- =========================================================================================
-- SECTION 2.2: PROMOTE EXECUTIVE DASHBOARD TO COMMON & RE-INDEX SORT ORDER
-- Ngày tạo: 2026-12-22
-- Nội dung:
--   1. Chuyển "GOV_DASHBOARD" từ phân khu GOVERNANCE sang đầu phân khu COMMON (SortOrder = 1)
--      để Cha Xứ / BĐH / Trưởng khối truy cập hàng tuần nhanh hơn.
--   2. Đánh lại SortOrder chuẩn cho các bản ghi chưa cấu hình thủ công trong COMMON & GOVERNANCE.
-- Lưu ý: Script viết 100% chuẩn PostgreSQL, idempotent, chạy trực tiếp được trên pgAdmin Query Tool.
-- =========================================================================================

BEGIN;

-- -----------------------------------------------------------------------------------------
-- 1. CHUYỂN "GOV_DASHBOARD" SANG ĐẦU PHÂN KHU "COMMON"
-- -----------------------------------------------------------------------------------------
UPDATE "FeaturePermissionRules"
SET "MasterCode" = 'COMMON',
    "SortOrder" = 1,
    "UpdatedAt" = NOW()
WHERE "FeatureCode" = 'GOV_DASHBOARD'
  AND ("MasterCode" IS DISTINCT FROM 'COMMON' OR "SortOrder" IS DISTINCT FROM 1);

-- -----------------------------------------------------------------------------------------
-- 2. ĐÁNH LẠI THỨ TỰ PHÂN KHU "COMMON" (CHỈ ÁP DỤNG CHO BẢN GHI CHƯA SỬA THỦ CÔNG)
-- -----------------------------------------------------------------------------------------
UPDATE "FeaturePermissionRules"
SET "SortOrder" = CASE "FeatureCode"
    WHEN 'GOV_DASHBOARD' THEN 1
    WHEN 'COM_ANNOUNCEMENTS' THEN 2
    WHEN 'COM_PARENT_MSG' THEN 3
    WHEN 'COM_LOOKUP' THEN 4
    WHEN 'COM_REGISTRATION' THEN 5
    WHEN 'COM_REG_STATUS' THEN 6
    ELSE "SortOrder"
END,
"UpdatedAt" = NOW()
WHERE "MasterCode" = 'COMMON'
  AND ("UpdatedBy" IS NULL OR TRIM("UpdatedBy") = '')
  AND "FeatureCode" IN (
      'GOV_DASHBOARD',
      'COM_ANNOUNCEMENTS',
      'COM_PARENT_MSG',
      'COM_LOOKUP',
      'COM_REGISTRATION',
      'COM_REG_STATUS'
  );

-- -----------------------------------------------------------------------------------------
-- 3. ĐÁNH LẠI THỨ TỰ PHÂN KHU "GOVERNANCE" (CHỈ ÁP DỤNG CHO BẢN GHI CHƯA SỬA THỦ CÔNG)
-- -----------------------------------------------------------------------------------------
UPDATE "FeaturePermissionRules"
SET "SortOrder" = CASE "FeatureCode"
    WHEN 'GOV_USERS' THEN 1
    WHEN 'GOV_ROTATION' THEN 2
    WHEN 'GOV_FEATURE_PERMS' THEN 3
    WHEN 'GOV_ACADEMIC_YEARS' THEN 4
    WHEN 'GOV_SYSTEM_LOGS' THEN 5
    WHEN 'GOV_POPUP_MANAGER' THEN 6
    ELSE "SortOrder"
END,
"UpdatedAt" = NOW()
WHERE "MasterCode" = 'GOVERNANCE'
  AND ("UpdatedBy" IS NULL OR TRIM("UpdatedBy") = '')
  AND "FeatureCode" IN (
      'GOV_USERS',
      'GOV_ROTATION',
      'GOV_FEATURE_PERMS',
      'GOV_ACADEMIC_YEARS',
      'GOV_SYSTEM_LOGS',
      'GOV_POPUP_MANAGER'
  );

COMMIT;
