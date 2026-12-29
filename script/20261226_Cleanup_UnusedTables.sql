-- ============================================================================
-- File: 20261226_Cleanup_UnusedTables.sql
-- Mục đích: Dọn dẹp 13 bảng không còn sử dụng trong schema public (PostgreSQL)
--           đã được đối chiếu với ParishDbContext và toàn bộ mã nguồn ứng dụng.
-- Cách chạy: Thực thi trực tiếp trên pgAdmin Query Tool (idempotent).
-- ============================================================================

BEGIN;

-- 1. Nhóm 4 bảng trùng tên / đã đổi tên (0 dòng dữ liệu)
DROP TABLE IF EXISTS public."GradeAuditLogs" CASCADE;
DROP TABLE IF EXISTS public."ParentMessageTemplates" CASCADE;
DROP TABLE IF EXISTS public."StudentRegistrationRequests" CASCADE;
DROP TABLE IF EXISTS public."UserRoleHistories" CASCADE;

-- 2. Nhóm 6 bảng sổ điểm & phân công GLV đời cũ (0 dòng dữ liệu)
DROP TABLE IF EXISTS public.student_grades CASCADE;
DROP TABLE IF EXISTS public.grade_columns CASCADE;
DROP TABLE IF EXISTS public.grading_formulas CASCADE;
DROP TABLE IF EXISTS public.attendance_score_rules CASCADE;
DROP TABLE IF EXISTS public.student_grade_summaries CASCADE;
DROP TABLE IF EXISTS public.teacher_classes CASCADE;

-- 3. Nhóm 3 bảng tính năng cũ đã gỡ khỏi source code (chỉ còn dữ liệu seed cũ)
DROP TABLE IF EXISTS public."UserHomepageWidgetConfigs" CASCADE;
DROP TABLE IF EXISTS public."HomepageWidgetDefinitions" CASCADE;
DROP TABLE IF EXISTS public."SystemLocalizationResources" CASCADE;

COMMIT;
