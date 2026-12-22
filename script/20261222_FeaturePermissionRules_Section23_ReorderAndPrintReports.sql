-- =========================================================================================
-- SECTION 2.3: REORDER 5 MASTER SECTIONS BY USAGE FREQUENCY & ADD ACD_PRINT_REPORTS
-- Ngày tạo: 2026-12-22
-- Nội dung:
--   1. Thêm idempotent nút "ACD_PRINT_REPORTS" (/PrintReports/Index) vào phân khu ACADEMIC
--      (loại trừ ProbationaryTeacher).
--   2. Sắp xếp lại SortOrder theo tần suất sử dụng cho các bản ghi chưa cấu hình thủ công
--      ở cả 4 phân khu ATTENDANCE, ACADEMIC, SACRAMENT, GOVERNANCE.
-- Lưu ý: Script viết 100% chuẩn PostgreSQL, idempotent, chạy trực tiếp được trên pgAdmin Query Tool.
-- =========================================================================================

BEGIN;

-- -----------------------------------------------------------------------------------------
-- 1. THÊM NÚT "ACD_PRINT_REPORTS" VÀO PHÂN KHU "ACADEMIC" (IDEMPOTENT)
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
    "SortOrder",
    "IsEnabled",
    "SeasonMode",
    "UpdatedAt"
)
SELECT
    'ACD_PRINT_REPORTS',
    'ACADEMIC',
    'In Phiếu Điểm, Giấy Khen & Chứng Chỉ',
    'In hàng loạt Phiếu liên lạc A5, Giấy khen cuối năm và Chứng chỉ Bí tích theo lớp',
    'bi-printer-fill',
    '/PrintReports/Index',
    'secondary',
    'Admin,SpiritualDirector,ExecutiveBoard,BranchHead,Teacher',
    FALSE,
    7,
    TRUE,
    'ALWAYS',
    NOW()
WHERE NOT EXISTS (
    SELECT 1 FROM "FeaturePermissionRules" WHERE "FeatureCode" = 'ACD_PRINT_REPORTS'
);

-- -----------------------------------------------------------------------------------------
-- 2. SẮP XẾP LẠI PHÂN KHU "ATTENDANCE" (MỖI THỨ 5 & CHÚA NHẬT)
-- -----------------------------------------------------------------------------------------
UPDATE "FeaturePermissionRules"
SET "SortOrder" = CASE "FeatureCode"
    WHEN 'ATT_QR_SCAN' THEN 1
    WHEN 'ATT_CLASS_BOOK' THEN 2
    WHEN 'ATT_ABSENCE_REQ' THEN 3
    WHEN 'ATT_MASS_CAMPAIGN' THEN 4
    WHEN 'ATT_MONTHLY_STAT' THEN 5
    WHEN 'ATT_STATISTICS' THEN 6
    ELSE "SortOrder"
END,
"UpdatedAt" = NOW()
WHERE "MasterCode" = 'ATTENDANCE'
  AND ("UpdatedBy" IS NULL OR TRIM("UpdatedBy") = '');

-- -----------------------------------------------------------------------------------------
-- 3. SẮP XẾP LẠI PHÂN KHU "ACADEMIC" (NHÓM LỚP & HỌC SINH -> NHÓM ĐIỂM & IN ẤN)
-- -----------------------------------------------------------------------------------------
UPDATE "FeaturePermissionRules"
SET "SortOrder" = CASE "FeatureCode"
    WHEN 'ACD_STUDENTS' THEN 1
    WHEN 'ACD_CLASSES' THEN 2
    WHEN 'ACD_LESSON_PLANS' THEN 3
    WHEN 'ACD_FACILITIES' THEN 4
    WHEN 'ACD_GRADEBOOK' THEN 5
    WHEN 'ACD_ATTENDANCE_SCORE_REVIEW' THEN 6
    WHEN 'ACD_PRINT_REPORTS' THEN 7
    ELSE "SortOrder"
END,
"UpdatedAt" = NOW()
WHERE "MasterCode" = 'ACADEMIC'
  AND ("UpdatedBy" IS NULL OR TRIM("UpdatedBy") = '');

-- -----------------------------------------------------------------------------------------
-- 4. SẮP XẾP LẠI PHÂN KHU "SACRAMENT" (SỔ BỘ & XÉT DUYỆT -> THEO MÙA)
-- -----------------------------------------------------------------------------------------
UPDATE "FeaturePermissionRules"
SET "SortOrder" = CASE "FeatureCode"
    WHEN 'SAC_REGISTRY' THEN 1
    WHEN 'SAC_EVALUATION' THEN 2
    WHEN 'SAC_ADMISSIONS' THEN 3
    WHEN 'SAC_PROMOTION' THEN 4
    ELSE "SortOrder"
END,
"UpdatedAt" = NOW()
WHERE "MasterCode" = 'SACRAMENT'
  AND ("UpdatedBy" IS NULL OR TRIM("UpdatedBy") = '');

-- -----------------------------------------------------------------------------------------
-- 5. SẮP XẾP LẠI PHÂN KHU "GOVERNANCE" (NHÂN SỰ & QUYỀN -> CẤU HÌNH & HỆ THỐNG)
-- -----------------------------------------------------------------------------------------
UPDATE "FeaturePermissionRules"
SET "SortOrder" = CASE "FeatureCode"
    WHEN 'GOV_USERS' THEN 1
    WHEN 'GOV_ROTATION' THEN 2
    WHEN 'GOV_FEATURE_PERMS' THEN 3
    WHEN 'GOV_ACADEMIC_YEARS' THEN 4
    WHEN 'GOV_POPUP_MANAGER' THEN 5
    WHEN 'GOV_SYSTEM_LOGS' THEN 6
    ELSE "SortOrder"
END,
"UpdatedAt" = NOW()
WHERE "MasterCode" = 'GOVERNANCE'
  AND ("UpdatedBy" IS NULL OR TRIM("UpdatedBy") = '');

COMMIT;
