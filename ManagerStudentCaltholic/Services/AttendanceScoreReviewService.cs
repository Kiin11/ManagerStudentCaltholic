using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// FEAT-P6-02 (TASK-ATT-01..07): Dịch vụ nghiệp vụ 5 bước Xem xét, Gợi ý & Chốt điểm Chuyên cần
    /// vào Sổ điểm học kỳ (chỉ dành cho GLV Chủ nhiệm ClassTeachers.RoleInClass = 'HEAD' và Admin Dry-run).
    /// </summary>
    public class AttendanceScoreReviewService : IAttendanceScoreReviewService
    {
        public const string HomeroomRoleInClass = "HEAD";

        private readonly ParishDbContext _context;
        private readonly IRedisAttendanceReviewService _redisReview;
        private readonly IGradeCalculationService _gradeCalc;
        private readonly ICacheService _cacheService;
        private readonly IAttendanceFormulaConfigService? _formulaConfigService;
        private readonly ILogger<AttendanceScoreReviewService> _logger;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public AttendanceScoreReviewService(
            ParishDbContext context,
            IRedisAttendanceReviewService redisReview,
            IGradeCalculationService gradeCalc,
            ICacheService cacheService,
            ILogger<AttendanceScoreReviewService> logger,
            IAttendanceFormulaConfigService? formulaConfigService = null)
        {
            _context = context;
            _redisReview = redisReview;
            _gradeCalc = gradeCalc;
            _cacheService = cacheService;
            _logger = logger;
            _formulaConfigService = formulaConfigService;
        }

        private static long GetUserId(ClaimsPrincipal user)
        {
            var raw = user?.FindFirstValue(ClaimTypes.NameIdentifier);
            return long.TryParse(raw, out var id) ? id : 0;
        }

        private static bool IsAdminUser(ClaimsPrincipal user) =>
            user?.Identity?.IsAuthenticated == true && user.IsInRole(UserRole.Admin);

        private static bool IsAdminOrBoardUser(ClaimsPrincipal user) =>
            user?.Identity?.IsAuthenticated == true
            && (user.IsInRole(UserRole.Admin) || user.IsInRole(UserRole.ExecutiveBoard));

        /// <summary>
        /// Patch #3: Chỉ tài khoản có Role = Teacher (không phải ProbationaryTeacher / BranchHead / Parent)
        /// mới được xét tư cách Chủ nhiệm (RoleInClass = 'HEAD').
        /// </summary>
        private static bool IsOfficialTeacherRole(ClaimsPrincipal user) =>
            user?.Identity?.IsAuthenticated == true && user.IsInRole(UserRole.Teacher);

        private sealed class CachedAccessFlag
        {
            public bool Allowed { get; set; }
        }

        public async Task<bool> CanAccessPageAsync(ClaimsPrincipal user)
        {
            if (user?.Identity?.IsAuthenticated != true) return false;
            if (IsAdminOrBoardUser(user)) return true;
            if (!IsOfficialTeacherRole(user)) return false;

            long uid = GetUserId(user);
            if (uid <= 0) return false;

            var currentYear = await _cacheService.GetOrSetAsync(
                CacheKeys.CurrentAcademicYear,
                async () => await _context.AcademicYears
                    .AsNoTracking()
                    .FirstOrDefaultAsync(y => y.IsCurrent),
                TimeSpan.FromHours(12));

            if (currentYear == null) return false;

            var cacheKey = CacheKeys.AttendanceReviewCanAccess(uid, currentYear.Id);
            var cachedFlag = await _cacheService.GetAsync<CachedAccessFlag>(cacheKey);
            if (cachedFlag != null)
            {
                return cachedFlag.Allowed;
            }

            bool allowed = await _context.ClassTeachers
                .AsNoTracking()
                .AnyAsync(ct => ct.UserId == uid
                             && ct.AcademicYearId == currentYear.Id
                             && ct.ClassRoom.AcademicYearId == currentYear.Id
                             && ct.RoleInClass == HomeroomRoleInClass);

            await _cacheService.SetAsync(cacheKey, new CachedAccessFlag { Allowed = allowed }, TimeSpan.FromMinutes(5));
            return allowed;
        }

        public async Task<bool> CanAccessClassAsync(ClaimsPrincipal user, int classId, int academicYearId)
        {
            if (user?.Identity?.IsAuthenticated != true || classId <= 0 || academicYearId <= 0) return false;
            if (IsAdminOrBoardUser(user))
            {
                return await _context.Classes
                    .AsNoTracking()
                    .AnyAsync(c => c.Id == classId && c.AcademicYearId == academicYearId);
            }

            if (!IsOfficialTeacherRole(user)) return false;

            long uid = GetUserId(user);
            if (uid <= 0) return false;

            return await _context.ClassTeachers
                .AsNoTracking()
                .AnyAsync(ct => ct.UserId == uid
                             && ct.ClassRoomId == classId
                             && ct.AcademicYearId == academicYearId
                             && ct.ClassRoom.AcademicYearId == academicYearId
                             && ct.RoleInClass == HomeroomRoleInClass);
        }

        public async Task<List<AttendanceReviewClassOptionDto>> GetAllowedClassesAsync(ClaimsPrincipal user, int academicYearId)
        {
            if (user?.Identity?.IsAuthenticated != true || academicYearId <= 0)
            {
                return new List<AttendanceReviewClassOptionDto>();
            }

            if (IsAdminOrBoardUser(user))
            {
                return await _context.Classes
                    .AsNoTracking()
                    .Where(c => c.AcademicYearId == academicYearId)
                    .OrderBy(c => c.GradeLevel)
                    .ThenBy(c => c.Name)
                    .Select(c => new AttendanceReviewClassOptionDto
                    {
                        ClassId = c.Id,
                        ClassName = c.Name,
                        GradeLevel = c.GradeLevel,
                        IsGradeLocked = c.IsGradeLocked
                    })
                    .ToListAsync();
            }

            if (!IsOfficialTeacherRole(user))
            {
                return new List<AttendanceReviewClassOptionDto>();
            }

            long uid = GetUserId(user);
            if (uid <= 0) return new List<AttendanceReviewClassOptionDto>();

            return await _context.ClassTeachers
                .AsNoTracking()
                .Where(ct => ct.UserId == uid
                          && ct.AcademicYearId == academicYearId
                          && ct.ClassRoom.AcademicYearId == academicYearId
                          && ct.RoleInClass == HomeroomRoleInClass)
                .Select(ct => new AttendanceReviewClassOptionDto
                {
                    ClassId = ct.ClassRoom.Id,
                    ClassName = ct.ClassRoom.Name,
                    GradeLevel = ct.ClassRoom.GradeLevel,
                    IsGradeLocked = ct.ClassRoom.IsGradeLocked
                })
                .Distinct()
                .OrderBy(c => c.GradeLevel)
                .ThenBy(c => c.ClassName)
                .ToListAsync();
        }

        public async Task<(bool Success, string? ErrorMessage, AttendanceReviewPageViewModel? Model)> BuildPageViewModelAsync(
            ClaimsPrincipal user,
            int? classId,
            int semester)
        {
            int normalizedSemester = semester == 2 ? 2 : 1;
            var currentYear = await _context.AcademicYears
                .AsNoTracking()
                .FirstOrDefaultAsync(y => y.IsCurrent);

            if (currentYear == null)
            {
                return (false, "Chưa có niên khóa nào được kích hoạt.", null);
            }

            bool isAdminOrBoard = IsAdminOrBoardUser(user);
            var allowedClasses = await GetAllowedClassesAsync(user, currentYear.Id);
            if (allowedClasses.Count == 0)
            {
                return (false, "Chỉ Giáo lý viên Chủ nhiệm (GLV Trưởng lớp), Ban Điều Hành và Quản trị viên mới được phép truy cập công cụ xem xét điểm chuyên cần.", null);
            }

            AttendanceReviewClassOptionDto? selected = classId.HasValue
                ? allowedClasses.FirstOrDefault(c => c.ClassId == classId.Value)
                : allowedClasses.First();

            if (selected == null)
            {
                return (false, "Bạn không có quyền truy cập lớp học này (chỉ Chủ nhiệm lớp mới được thao tác).", null);
            }

            bool forceDryRun = isAdminOrBoard || selected.IsGradeLocked;
            string fullName = user.FindFirst("FullName")?.Value ?? user.Identity?.Name ?? "Giáo lý viên";

            var model = new AttendanceReviewPageViewModel
            {
                AcademicYearId = currentYear.Id,
                AcademicYearName = currentYear.Name,
                SelectedClassId = selected.ClassId,
                SelectedClassName = selected.ClassName,
                SelectedGradeLevel = selected.GradeLevel,
                SelectedSemester = normalizedSemester,
                IsAdmin = isAdminOrBoard,
                CanManageParishSample = isAdminOrBoard,
                IsHomeroomTeacher = !isAdminOrBoard,
                IsGradeLocked = selected.IsGradeLocked,
                ForceDryRunOnly = forceDryRun,
                InitialDryRunMode = forceDryRun,
                CurrentUserFullName = fullName,
                CurrentUserRoleLabel = user.IsInRole(UserRole.Admin)
                    ? "Quản trị viên (Chỉ Dry-run)"
                    : user.IsInRole(UserRole.ExecutiveBoard)
                        ? "Ban Điều Hành (Quản trị Mẫu & Dry-run)"
                        : "GLV Chủ nhiệm",
                AllowedClasses = allowedClasses
            };

            return (true, null, model);
        }

        public async Task<(bool Success, int StatusCode, string? ErrorMessage, AttendanceReviewInitResponseDto? Data)> GetInitialStateAsync(
            ClaimsPrincipal user,
            int classId,
            int semester,
            bool? requestedDryRun)
        {
            int normalizedSemester = semester == 2 ? 2 : 1;
            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return (false, StatusCodes.Status400BadRequest, "Chưa có niên khóa hiện hành.", null);
            }

            if (!await CanAccessClassAsync(user, classId, currentYear.Id))
            {
                return (false, StatusCodes.Status403Forbidden, "Bạn không phải GLV Chủ nhiệm của lớp này.", null);
            }

            var targetClass = await _context.Classes
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == classId && c.AcademicYearId == currentYear.Id);

            if (targetClass == null)
            {
                return (false, StatusCodes.Status404NotFound, "Không tìm thấy lớp học.", null);
            }

            bool isAdminOrBoard = IsAdminOrBoardUser(user);
            long uid = GetUserId(user);
            bool canSaveReal = !isAdminOrBoard && !targetClass.IsGradeLocked;
            bool isDryRun = !canSaveReal || (requestedDryRun == true);

            // Pre-check cột Chuyên cần trên GradeConfigurations
            var attendanceCol = await FindEffectiveAttendanceColumnAsync(currentYear.Id, targetClass.Id, targetClass.GradeLevel, normalizedSemester);

            // Đọc cấu hình DB (nếu đã lưu) và Dry-run Meta trên Redis (nếu đang Dry-run)
            var dbConfig = await _context.AttendanceGradingConfigs
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.AcademicYearId == currentYear.Id
                                       && c.ClassRoomId == targetClass.Id
                                       && c.Semester == normalizedSemester);

            RedisDryRunMetaDto? dryMeta = isDryRun
                ? await _redisReview.GetDryRunMetaAsync(currentYear.Id, normalizedSemester, targetClass.Id, uid)
                : null;

            // Xác định hệ số & trạng thái Pre-check (Patch #2)
            int? resolvedWeight = null;
            bool isAssumedWeight = false;
            bool requiresWeightSetup = false;

            if (attendanceCol != null)
            {
                resolvedWeight = attendanceCol.WeightFactor;
                isAssumedWeight = false;
                requiresWeightSetup = false;
            }
            else if (isDryRun && dryMeta != null && dryMeta.AssumedAttendanceWeight is >= 1 and <= 5)
            {
                resolvedWeight = dryMeta.AssumedAttendanceWeight;
                isAssumedWeight = true;
                requiresWeightSetup = false;
            }
            else
            {
                requiresWeightSetup = true;
            }

            // Khung thời gian mặc định theo học kỳ nếu chưa cấu hình
            var (defaultFrom, defaultTo) = GetDefaultSemesterRange(currentYear, normalizedSemester);
            DateTime effectiveFrom = isDryRun && dryMeta?.FromDate != null
                ? dryMeta.FromDate.Value.Date
                : (dbConfig?.FromDate.Date ?? defaultFrom);
            DateTime effectiveTo = isDryRun && dryMeta?.ToDate != null
                ? dryMeta.ToDate.Value.Date
                : (dbConfig?.ToDate.Date ?? defaultTo);

            // FEAT-ATT-SAMPLE: Nạp công thức 2 tầng (CLASS_CUSTOM -> PARISH_SAMPLE -> legacy -> mặc định 2026-2027)
            AttendanceHybridFormulaDto formula;
            AttendanceFormulaSourceInfoDto formulaSource;

            if (_formulaConfigService != null)
            {
                var legacyFallback = dbConfig != null
                    ? new AttendanceGradingConfigFallbackDto
                    {
                        FormulaJson = dbConfig.FormulaJson,
                        UpdatedAt = dbConfig.UpdatedAt,
                        UpdatedBy = dbConfig.UpdatedBy
                    }
                    : null;

                (formula, formulaSource) = await _formulaConfigService.GetEffectiveConfigAsync(
                    currentYear.Id,
                    normalizedSemester,
                    targetClass.Id,
                    targetClass.Name,
                    targetClass.GradeLevel,
                    resolvedWeight ?? 2,
                    user,
                    targetClass.IsGradeLocked,
                    legacyFallback);

                if (isDryRun && dryMeta?.Formula != null)
                {
                    formula = dryMeta.Formula;
                    formula.AttendanceColumnWeight = resolvedWeight ?? 2;
                }
            }
            else
            {
                formula = ResolveEffectiveFormula(dbConfig, isDryRun ? dryMeta : null, resolvedWeight ?? 2);
                formulaSource = new AttendanceFormulaSourceInfoDto
                {
                    ScopeType = "DEFAULT",
                    ScopeLabel = "Mặc định hệ thống (Quy ước 2026–2027)",
                    CanManageParishSample = isAdminOrBoard,
                    CanCustomizeClassFormula = canSaveReal,
                    IsSundayMassExemptDefault = AttendanceHybridFormulaEngine.IsSundayMassExemptClass(targetClass.Name, targetClass.GradeLevel)
                };
            }

            // Khôi phục hàng đợi Bước 5 từ Redis (TTL 12h)
            var queue = await _redisReview.GetReviewQueueAsync(currentYear.Id, normalizedSemester, targetClass.Id, uid, isDryRun);

            var data = new AttendanceReviewInitResponseDto
            {
                AcademicYearId = currentYear.Id,
                AcademicYearName = currentYear.Name,
                ClassId = targetClass.Id,
                ClassName = targetClass.Name,
                GradeLevel = targetClass.GradeLevel,
                Semester = normalizedSemester,
                IsAdmin = isAdminOrBoard,
                CanManageParishSample = isAdminOrBoard,
                IsGradeLocked = targetClass.IsGradeLocked,
                CanSaveRealToDb = canSaveReal,
                IsDryRun = isDryRun,
                HasAttendanceColumnInDb = attendanceCol != null,
                AttendanceColumnId = attendanceCol?.Id,
                AttendanceColumnName = attendanceCol?.DisplayName ?? "Chuyên cần",
                AttendanceColumnWeight = resolvedWeight,
                IsAssumedWeight = isAssumedWeight,
                RequiresWeightSetup = requiresWeightSetup,
                HasSavedTimeWindow = dbConfig != null || (isDryRun && dryMeta?.FromDate != null),
                FromDate = effectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ToDate = effectiveTo.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Formula = formula,
                FormulaSource = formulaSource,
                ReviewQueue = queue,
                RedisTtlHours = 12
            };

            return (true, StatusCodes.Status200OK, null, data);
        }

        public async Task<(bool Success, int StatusCode, string Message, int? AttendanceColumnId, int WeightFactor, bool IsAssumedWeight)> EnsureAttendanceColumnAsync(
            ClaimsPrincipal user,
            EnsureAttendanceColumnRequestDto request)
        {
            if (request == null || request.ClassId <= 0 || request.Semester is < 1 or > 2 || request.WeightFactor is < 1 or > 5)
            {
                return (false, StatusCodes.Status400BadRequest, "Thông tin hệ số cột điểm chuyên cần không hợp lệ.", null, 1, false);
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return (false, StatusCodes.Status400BadRequest, "Chưa có niên khóa hiện hành.", null, 1, false);
            }

            if (!await CanAccessClassAsync(user, request.ClassId, currentYear.Id))
            {
                return (false, StatusCodes.Status403Forbidden, "Bạn không có quyền thiết lập cột chuyên cần cho lớp này.", null, 1, false);
            }

            var targetClass = await _context.Classes
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == request.ClassId && c.AcademicYearId == currentYear.Id);

            if (targetClass == null)
            {
                return (false, StatusCodes.Status404NotFound, "Không tìm thấy lớp học.", null, 1, false);
            }

            // Nếu đã có sẵn trong PostgreSQL -> trả về ngay (không tạo trùng)
            var existing = await FindEffectiveAttendanceColumnAsync(currentYear.Id, targetClass.Id, targetClass.GradeLevel, request.Semester);
            if (existing != null)
            {
                return (true, StatusCodes.Status200OK, "Lớp đã có sẵn cột điểm Chuyên cần.", existing.Id, existing.WeightFactor, false);
            }

            bool isAdminOrBoard = IsAdminOrBoardUser(user);
            long uid = GetUserId(user);
            bool mustUseDryRun = request.IsDryRun || isAdminOrBoard || targetClass.IsGradeLocked;

            // Trường hợp 3 (Patch #2): Admin / Dry-run / Khóa sổ -> chỉ lưu Hệ số giả định lên Redis (TTL 12h)
            if (mustUseDryRun)
            {
                var meta = await _redisReview.GetDryRunMetaAsync(currentYear.Id, request.Semester, targetClass.Id, uid)
                    ?? new RedisDryRunMetaDto
                    {
                        AcademicYearId = currentYear.Id,
                        Semester = RedisAttendanceReviewService.FormatSemesterToken(request.Semester),
                        ClassId = targetClass.Id,
                        UserId = uid
                    };

                meta.AssumedAttendanceWeight = request.WeightFactor;
                await _redisReview.SaveDryRunMetaAsync(meta);

                return (true, StatusCodes.Status200OK, $"Đã thiết lập hệ số giả định (Hệ số {request.WeightFactor}) cho phiên Dry-run trên Redis (TTL 12h).", null, request.WeightFactor, true);
            }

            // Trường hợp 2 (Patch #2): Chủ nhiệm ở Chế độ Chấm thật & Sổ chưa khóa -> khởi tạo cột thật vào PostgreSQL
            int createdId = 0;
            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var tx = await _context.Database.BeginTransactionAsync();

                var doubleCheck = await FindEffectiveAttendanceColumnAsync(currentYear.Id, targetClass.Id, targetClass.GradeLevel, request.Semester);
                if (doubleCheck != null)
                {
                    createdId = doubleCheck.Id;
                    await tx.CommitAsync();
                    return;
                }

                var maxIndex = await _context.GradeConfigurations
                    .Where(g => g.AcademicYearId == currentYear.Id
                             && g.Semester == request.Semester
                             && (g.GradeLevel == "ALL" || g.GradeLevel == targetClass.GradeLevel)
                             && (g.ClassRoomId == null || g.ClassRoomId == targetClass.Id))
                    .MaxAsync(g => (int?)g.ColumnIndex) ?? 0;

                var newCol = new GradeConfiguration
                {
                    AcademicYearId = currentYear.Id,
                    GradeLevel = targetClass.GradeLevel,
                    ClassRoomId = targetClass.Id,
                    Semester = request.Semester,
                    ScoreType = GradeConfiguration.ScoreTypeAttendance,
                    DisplayName = "Chuyên cần",
                    WeightFactor = request.WeightFactor,
                    ColumnIndex = maxIndex + 1,
                    IsSacramentExam = false,
                    IsRequired = true,
                    CreatedAt = DateTime.UtcNow
                };

                _context.GradeConfigurations.Add(newCol);
                await _context.SaveChangesAsync();
                await tx.CommitAsync();
                createdId = newCol.Id;
            });

            await _cacheService.InvalidateGradeConfigsCacheAsync(currentYear.Id, targetClass.GradeLevel, targetClass.Id);

            return (true, StatusCodes.Status200OK, $"Đã khởi tạo cột điểm Chuyên cần (Hệ số {request.WeightFactor}) cho Học kỳ {request.Semester}.", createdId, request.WeightFactor, false);
        }

        public async Task<(bool Success, int StatusCode, string Message, List<string> Warnings)> SaveTimeWindowAndFormulaAsync(
            ClaimsPrincipal user,
            SaveTimeWindowAndFormulaRequestDto request)
        {
            var warnings = new List<string>();
            if (request == null || request.ClassId <= 0 || request.Semester is < 1 or > 2)
            {
                return (false, StatusCodes.Status400BadRequest, "Dữ liệu khung thời gian không hợp lệ.", warnings);
            }

            if (request.FromDate.Date > request.ToDate.Date)
            {
                return (false, StatusCodes.Status400BadRequest, "Ngày bắt đầu (From) phải nhỏ hơn hoặc bằng ngày kết thúc (To).", warnings);
            }

            if (request.Formula != null)
            {
                var (valid, err, formulaWarnings) = AttendanceHybridFormulaEngine.ValidateFormula(request.Formula);
                warnings.AddRange(formulaWarnings);
                if (!valid)
                {
                    return (false, StatusCodes.Status400BadRequest, err ?? "Công thức không hợp lệ.", warnings);
                }
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return (false, StatusCodes.Status400BadRequest, "Chưa có niên khóa hiện hành.", warnings);
            }

            if (!await CanAccessClassAsync(user, request.ClassId, currentYear.Id))
            {
                return (false, StatusCodes.Status403Forbidden, "Bạn không phải GLV Chủ nhiệm của lớp này.", warnings);
            }

            var targetClass = await _context.Classes
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == request.ClassId && c.AcademicYearId == currentYear.Id);

            if (targetClass == null)
            {
                return (false, StatusCodes.Status404NotFound, "Không tìm thấy lớp học.", warnings);
            }

            bool isAdminOrBoard = IsAdminOrBoardUser(user);
            long uid = GetUserId(user);
            bool saveToDryRunOnly = request.IsDryRun || isAdminOrBoard || targetClass.IsGradeLocked;

            if (saveToDryRunOnly)
            {
                var meta = await _redisReview.GetDryRunMetaAsync(currentYear.Id, request.Semester, targetClass.Id, uid)
                    ?? new RedisDryRunMetaDto
                    {
                        AcademicYearId = currentYear.Id,
                        Semester = RedisAttendanceReviewService.FormatSemesterToken(request.Semester),
                        ClassId = targetClass.Id,
                        UserId = uid
                    };

                meta.FromDate = request.FromDate.Date;
                meta.ToDate = request.ToDate.Date;
                if (request.Formula != null)
                {
                    meta.Formula = request.Formula;
                }

                await _redisReview.SaveDryRunMetaAsync(meta);
                return (true, StatusCodes.Status200OK, "Đã lưu tạm khung thời gian & công thức vào phiên Dry-run Redis (TTL 12h).", warnings);
            }

            string formulaJson = JsonSerializer.Serialize(
                request.Formula ?? AttendanceHybridFormulaDto.CreateDefault(),
                JsonOptions);
            string updatedBy = user.Identity?.Name ?? "GLV";

            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var tx = await _context.Database.BeginTransactionAsync();

                var existing = await _context.AttendanceGradingConfigs
                    .FirstOrDefaultAsync(c => c.AcademicYearId == currentYear.Id
                                           && c.ClassRoomId == targetClass.Id
                                           && c.Semester == request.Semester);

                if (existing == null)
                {
                    _context.AttendanceGradingConfigs.Add(new AttendanceGradingConfig
                    {
                        AcademicYearId = currentYear.Id,
                        ClassRoomId = targetClass.Id,
                        Semester = request.Semester,
                        FromDate = request.FromDate.Date,
                        ToDate = request.ToDate.Date,
                        FormulaJson = formulaJson,
                        UpdatedByUserId = uid > 0 ? uid : null,
                        UpdatedBy = updatedBy,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    });
                }
                else
                {
                    existing.FromDate = request.FromDate.Date;
                    existing.ToDate = request.ToDate.Date;
                    if (request.Formula != null)
                    {
                        existing.FormulaJson = formulaJson;
                    }
                    existing.UpdatedByUserId = uid > 0 ? uid : null;
                    existing.UpdatedBy = updatedBy;
                    existing.UpdatedAt = DateTime.UtcNow;
                }

                await _context.SaveChangesAsync();
                await tx.CommitAsync();
            });

            // Đồng bộ lưu bản CLASS_CUSTOM vào AttendanceFormulaConfigs khi Chủ nhiệm lưu công thức thật
            if (request.Formula != null && _formulaConfigService != null)
            {
                await _formulaConfigService.SaveClassCustomAsync(user, currentYear.Id, request.Semester, targetClass.Id, request.Formula);
            }

            return (true, StatusCodes.Status200OK, "Đã lưu khung thời gian & công thức tùy chỉnh cho lớp thành công.", warnings);
        }

        public async Task<(bool Success, int StatusCode, string? ErrorMessage, AttendanceStudentsQueryResponseDto? Data)> GetStudentsWithStatsAsync(
            ClaimsPrincipal user,
            int classId,
            int semester,
            DateTime fromDate,
            DateTime toDate,
            string? searchTerm,
            bool onlyMissing,
            bool isDryRun)
        {
            int normalizedSemester = semester == 2 ? 2 : 1;
            if (fromDate.Date > toDate.Date)
            {
                return (false, StatusCodes.Status400BadRequest, "Khoảng ngày không hợp lệ (Từ ngày phải <= Đến ngày).", null);
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return (false, StatusCodes.Status400BadRequest, "Chưa có niên khóa hiện hành.", null);
            }

            if (!await CanAccessClassAsync(user, classId, currentYear.Id))
            {
                return (false, StatusCodes.Status403Forbidden, "Bạn không có quyền xem danh sách học sinh lớp này.", null);
            }

            var targetClass = await _context.Classes
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == classId && c.AcademicYearId == currentYear.Id);

            if (targetClass == null)
            {
                return (false, StatusCodes.Status404NotFound, "Không tìm thấy lớp học.", null);
            }

            long uid = GetUserId(user);
            bool effectiveDryRun = isDryRun || IsAdminOrBoardUser(user) || targetClass.IsGradeLocked;

            var items = await BuildStudentStatsListInternalAsync(
                currentYear.Id,
                targetClass,
                normalizedSemester,
                fromDate.Date,
                toDate.Date,
                uid,
                effectiveDryRun);

            int totalClassStudents = items.Count;
            int inQueueCount = items.Count(x => x.IsInReviewQueue);
            int missingCount = items.Count(x => !x.HasExistingDbScore && !x.IsInReviewQueue);

            IEnumerable<AttendanceStudentStatsItemDto> filtered = items;
            if (onlyMissing)
            {
                filtered = filtered.Where(x => !x.HasExistingDbScore && !x.IsInReviewQueue);
            }

            if (!string.IsNullOrWhiteSpace(searchTerm))
            {
                string normQuery = NormalizeSearchText(searchTerm);
                filtered = filtered.Where(x =>
                    NormalizeSearchText(x.DisplayName).Contains(normQuery, StringComparison.Ordinal)
                    || NormalizeSearchText(x.StudentCode).Contains(normQuery, StringComparison.Ordinal)
                    || x.HistoricalCodes.Any(hc => NormalizeSearchText(hc).Contains(normQuery, StringComparison.Ordinal)));
            }

            var response = new AttendanceStudentsQueryResponseDto
            {
                TotalClassStudents = totalClassStudents,
                MissingAttendanceCount = missingCount,
                InQueueCount = inQueueCount,
                Students = filtered.ToList()
            };

            return (true, StatusCodes.Status200OK, null, response);
        }

        public async Task<(bool Success, int StatusCode, string Message, RedisAttendanceReviewItemDto? SavedItem)> SaveSingleItemToQueueAsync(
            ClaimsPrincipal user,
            SaveReviewItemToRedisRequestDto request)
        {
            if (request == null || request.ClassId <= 0 || request.Semester is < 1 or > 2 || request.StudentId <= 0 || request.EnrollmentId <= 0)
            {
                return (false, StatusCodes.Status400BadRequest, "Dữ liệu lưu điểm tạm không hợp lệ.", null);
            }

            if (request.FinalScore < 0.0m || request.FinalScore > 10.0m || request.SuggestedScore < 0.0m || request.SuggestedScore > 10.0m)
            {
                return (false, StatusCodes.Status400BadRequest, "Điểm chuyên cần bắt buộc nằm trong khoảng [0.0, 10.0].", null);
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return (false, StatusCodes.Status400BadRequest, "Chưa có niên khóa hiện hành.", null);
            }

            if (!await CanAccessClassAsync(user, request.ClassId, currentYear.Id))
            {
                return (false, StatusCodes.Status403Forbidden, "Bạn không có quyền thao tác lớp học này.", null);
            }

            var targetClass = await _context.Classes
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == request.ClassId && c.AcademicYearId == currentYear.Id);

            if (targetClass == null)
            {
                return (false, StatusCodes.Status404NotFound, "Không tìm thấy lớp học.", null);
            }

            long uid = GetUserId(user);
            var linkedStudentId = await StaffSelfActionGuard.GetLinkedStudentIdAsync(_context, uid);
            if (StaffSelfActionGuard.IsSelfStudentAction(linkedStudentId, request.StudentId))
            {
                return (false, StatusCodes.Status403Forbidden, "Không được phép tự chấm điểm chuyên cần cho chính mình.", null);
            }

            var enrollment = await _context.Enrollments
                .Include(e => e.Student)
                .Include(e => e.GradeRecords)
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == request.EnrollmentId
                                       && e.StudentId == request.StudentId
                                       && e.ClassRoomId == targetClass.Id
                                       && e.Student.IsActive);

            if (enrollment == null)
            {
                return (false, StatusCodes.Status404NotFound, "Không tìm thấy học sinh trong danh sách lớp chủ nhiệm.", null);
            }

            bool effectiveDryRun = request.IsDryRun || IsAdminOrBoardUser(user) || targetClass.IsGradeLocked;
            var (tempAvg, tempRank) = await ComputePreviewSemesterAverageAsync(
                currentYear.Id,
                targetClass,
                request.Semester,
                enrollment,
                Math.Round(request.FinalScore, 2, MidpointRounding.AwayFromZero),
                request.AttendanceColumnWeight);

            var reviewItem = new RedisAttendanceReviewItemDto
            {
                AcademicYearId = currentYear.Id,
                Semester = RedisAttendanceReviewService.FormatSemesterToken(request.Semester),
                ClassId = targetClass.Id,
                UserId = uid,
                StudentId = enrollment.StudentId,
                EnrollmentId = enrollment.Id,
                StudentCode = enrollment.Student.StudentCode,
                FullName = $"{enrollment.Student.ChristianName} {enrollment.Student.FirstName} {enrollment.Student.LastName}".Trim(),
                AttendanceColumnWeight = Math.Clamp(request.AttendanceColumnWeight, 1, 5),
                IsAssumedWeight = request.IsAssumedWeight,
                ClassAttendanceScore = request.ClassAttendanceScore.HasValue ? Math.Round(request.ClassAttendanceScore.Value, 2, MidpointRounding.AwayFromZero) : null,
                SundayMassAttendanceScore = request.SundayMassAttendanceScore.HasValue ? Math.Round(request.SundayMassAttendanceScore.Value, 2, MidpointRounding.AwayFromZero) : null,
                AttendanceAverageBeforeBonus = request.AttendanceAverageBeforeBonus.HasValue ? Math.Round(request.AttendanceAverageBeforeBonus.Value, 2, MidpointRounding.AwayFromZero) : null,
                ThursdayBonusScore = Math.Round(Math.Clamp(request.ThursdayBonusScore, 0m, 5m), 2, MidpointRounding.AwayFromZero),
                SundayMassIncluded = request.SundayMassIncluded,
                UnexcusedRemindedOnTime = request.UnexcusedRemindedOnTime,
                SuggestedScore = Math.Round(request.SuggestedScore, 2, MidpointRounding.AwayFromZero),
                FinalDryRunScore = Math.Round(request.FinalScore, 2, MidpointRounding.AwayFromZero),
                IsManualOverride = request.IsManualOverride,
                ManualNote = string.IsNullOrWhiteSpace(request.ManualNote) ? null : request.ManualNote.Trim(),
                Breakdown = string.IsNullOrWhiteSpace(request.Breakdown) ? string.Empty : request.Breakdown.Trim(),
                TempSemesterAverage = tempAvg,
                TempRank = tempRank,
                UpdatedAtUtc = DateTime.UtcNow
            };

            await _redisReview.SaveReviewItemAsync(reviewItem, effectiveDryRun);

            string modeText = effectiveDryRun ? "Redis Dry-run (TTL 12h)" : "hàng đợi Bước 5 (Redis Draft - TTL 12h)";
            return (true, StatusCodes.Status200OK, $"Đã lưu điểm cho {reviewItem.FullName} vào {modeText}.", reviewItem);
        }

        public async Task<(bool Success, int StatusCode, string Message, List<RedisAttendanceReviewItemDto>? SavedItems)> BatchCalculateToQueueAsync(
            ClaimsPrincipal user,
            BatchDryRunToRedisRequestDto request)
        {
            if (request == null || request.ClassId <= 0 || request.Semester is < 1 or > 2)
            {
                return (false, StatusCodes.Status400BadRequest, "Dữ liệu tính thử hàng loạt không hợp lệ.", null);
            }

            if (request.FromDate.Date > request.ToDate.Date)
            {
                return (false, StatusCodes.Status400BadRequest, "Khoảng ngày không hợp lệ.", null);
            }

            var (valid, err, _) = AttendanceHybridFormulaEngine.ValidateFormula(request.Formula);
            if (!valid)
            {
                return (false, StatusCodes.Status400BadRequest, err ?? "Công thức tính điểm không hợp lệ.", null);
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return (false, StatusCodes.Status400BadRequest, "Chưa có niên khóa hiện hành.", null);
            }

            if (!await CanAccessClassAsync(user, request.ClassId, currentYear.Id))
            {
                return (false, StatusCodes.Status403Forbidden, "Bạn không có quyền thao tác lớp học này.", null);
            }

            var targetClass = await _context.Classes
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == request.ClassId && c.AcademicYearId == currentYear.Id);

            if (targetClass == null)
            {
                return (false, StatusCodes.Status404NotFound, "Không tìm thấy lớp học.", null);
            }

            long uid = GetUserId(user);
            var linkedStudentId = await StaffSelfActionGuard.GetLinkedStudentIdAsync(_context, uid);
            bool effectiveDryRun = request.IsDryRun || IsAdminOrBoardUser(user) || targetClass.IsGradeLocked;

            var students = await BuildStudentStatsListInternalAsync(
                currentYear.Id,
                targetClass,
                request.Semester,
                request.FromDate.Date,
                request.ToDate.Date,
                uid,
                effectiveDryRun);

            var targets = students
                .Where(s => !StaffSelfActionGuard.IsSelfStudentAction(linkedStudentId, s.StudentId))
                .Where(s => !request.OnlyMissingStudents || (!s.HasExistingDbScore && !s.IsInReviewQueue))
                .ToList();

            if (targets.Count == 0)
            {
                return (true, StatusCodes.Status200OK, "Không có học sinh nào cần tính bổ sung.", new List<RedisAttendanceReviewItemDto>());
            }

            int weight = Math.Clamp(request.AttendanceColumnWeight, 1, 5);
            var semToken = RedisAttendanceReviewService.FormatSemesterToken(request.Semester);
            var batchItems = new List<RedisAttendanceReviewItemDto>(targets.Count);

            foreach (var st in targets)
            {
                var calc = AttendanceHybridFormulaEngine.Calculate(st.Stats, request.Formula);
                var (tempAvg, tempRank) = ComputePreviewFromOtherScores(
                    st.OtherScores,
                    calc.SuggestedScore,
                    weight,
                    st.CombinedAttendanceRate,
                    targetClass.GradeLevel,
                    request.Semester);

                batchItems.Add(new RedisAttendanceReviewItemDto
                {
                    AcademicYearId = currentYear.Id,
                    Semester = semToken,
                    ClassId = targetClass.Id,
                    UserId = uid,
                    StudentId = st.StudentId,
                    EnrollmentId = st.EnrollmentId,
                    StudentCode = st.StudentCode,
                    FullName = st.DisplayName,
                    AttendanceColumnWeight = weight,
                    IsAssumedWeight = request.IsAssumedWeight,
                    ClassAttendanceScore = calc.ClassAttendanceScore,
                    SundayMassAttendanceScore = calc.SundayMassAttendanceScore,
                    AttendanceAverageBeforeBonus = calc.AttendanceAverageBeforeBonus,
                    ThursdayBonusScore = calc.ThursdayBonusScore,
                    SundayMassIncluded = calc.SundayMassIncluded,
                    UnexcusedRemindedOnTime = st.Stats.SundayClassUnexcusedRemindedOnTime,
                    SuggestedScore = calc.SuggestedScore,
                    FinalDryRunScore = calc.SuggestedScore,
                    IsManualOverride = false,
                    ManualNote = null,
                    Breakdown = calc.Breakdown,
                    TempSemesterAverage = tempAvg,
                    TempRank = tempRank,
                    UpdatedAtUtc = DateTime.UtcNow
                });
            }

            await _redisReview.SaveReviewItemsBatchAsync(batchItems, effectiveDryRun);

            return (true, StatusCodes.Status200OK, $"Đã tính nhanh và lưu {batchItems.Count} học sinh vào Redis (TTL 12h).", batchItems);
        }

        public async Task<(bool Success, int StatusCode, string Message)> RemoveItemFromQueueAsync(
            ClaimsPrincipal user,
            RemoveReviewItemRequestDto request)
        {
            if (request == null || request.ClassId <= 0 || request.Semester is < 1 or > 2 || request.StudentId <= 0)
            {
                return (false, StatusCodes.Status400BadRequest, "Thông tin xóa khỏi danh sách không hợp lệ.");
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return (false, StatusCodes.Status400BadRequest, "Chưa có niên khóa hiện hành.");
            }

            if (!await CanAccessClassAsync(user, request.ClassId, currentYear.Id))
            {
                return (false, StatusCodes.Status403Forbidden, "Bạn không có quyền thao tác lớp học này.");
            }

            long uid = GetUserId(user);
            await _redisReview.RemoveReviewItemAsync(currentYear.Id, request.Semester, request.ClassId, uid, request.StudentId, request.IsDryRun);

            return (true, StatusCodes.Status200OK, "Đã xóa học sinh khỏi danh sách Bước 5.");
        }

        public async Task<(bool Success, int StatusCode, string Message)> EndDryRunAsync(
            ClaimsPrincipal user,
            EndDryRunRequestDto request)
        {
            if (request == null || request.ClassId <= 0 || request.Semester is < 1 or > 2)
            {
                return (false, StatusCodes.Status400BadRequest, "Thông tin phiên Dry-run không hợp lệ.");
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return (false, StatusCodes.Status400BadRequest, "Chưa có niên khóa hiện hành.");
            }

            if (!await CanAccessClassAsync(user, request.ClassId, currentYear.Id))
            {
                return (false, StatusCodes.Status403Forbidden, "Bạn không có quyền kết thúc phiên Dry-run lớp này.");
            }

            long uid = GetUserId(user);
            int cleared = await _redisReview.ClearSessionAsync(currentYear.Id, request.Semester, request.ClassId, uid, isDryRun: true);

            return (true, StatusCodes.Status200OK, $"Đã kết thúc Dry-run và xóa sạch {cleared} key tạm trên Redis (không ghi dữ liệu xuống Database).");
        }

        public async Task<(bool Success, int StatusCode, string Message, int CommittedCount)> CommitQueueToGradebookAsync(
            ClaimsPrincipal user,
            CommitAttendanceScoresRequestDto request,
            string ipAddress)
        {
            if (request == null || request.ClassId <= 0 || request.Semester is < 1 or > 2)
            {
                return (false, StatusCodes.Status400BadRequest, "Yêu cầu chốt điểm không hợp lệ.", 0);
            }

            // Patch #3: Admin & Ban Điều Hành tuyệt đối không được lưu thật vào PostgreSQL (chỉ chạy Dry-run & quản trị mẫu)
            if (IsAdminOrBoardUser(user) || !IsOfficialTeacherRole(user))
            {
                return (false, StatusCodes.Status403Forbidden, "Chỉ Giáo lý viên Chủ nhiệm của lớp mới có quyền chốt lưu điểm thật vào Sổ điểm.", 0);
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return (false, StatusCodes.Status400BadRequest, "Chưa có niên khóa hiện hành.", 0);
            }

            if (!await CanAccessClassAsync(user, request.ClassId, currentYear.Id))
            {
                return (false, StatusCodes.Status403Forbidden, "Bạn không phải GLV Chủ nhiệm của lớp này.", 0);
            }

            var targetClass = await _context.Classes
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == request.ClassId && c.AcademicYearId == currentYear.Id);

            if (targetClass == null)
            {
                return (false, StatusCodes.Status404NotFound, "Không tìm thấy lớp học.", 0);
            }

            if (targetClass.IsGradeLocked)
            {
                return (false, StatusCodes.Status403Forbidden, "Sổ điểm lớp này đã bị khóa bởi Ban Điều Hành, không thể chốt lưu điểm thật.", 0);
            }

            long uid = GetUserId(user);
            var queueItems = await _redisReview.GetReviewQueueAsync(currentYear.Id, request.Semester, targetClass.Id, uid, request.FromDryRun);
            if (queueItems.Count == 0)
            {
                return (false, StatusCodes.Status400BadRequest, "Danh sách Bước 5 đang trống, chưa có học sinh nào để lưu vào Sổ điểm.", 0);
            }

            // Validate chặt chẽ biên [0.0, 10.0] và chống tự chấm điểm
            var linkedStudentId = await StaffSelfActionGuard.GetLinkedStudentIdAsync(_context, uid);
            foreach (var item in queueItems)
            {
                if (item.FinalDryRunScore < 0.0m || item.FinalDryRunScore > 10.0m)
                {
                    return (false, StatusCodes.Status400BadRequest, $"Điểm của học sinh {item.FullName} ({item.FinalDryRunScore}) nằm ngoài phạm vi [0.0, 10.0].", 0);
                }

                if (StaffSelfActionGuard.IsSelfStudentAction(linkedStudentId, item.StudentId))
                {
                    return (false, StatusCodes.Status403Forbidden, "Không được phép tự chốt điểm chuyên cần cho chính mình.", 0);
                }
            }

            var dryMeta = request.FromDryRun
                ? await _redisReview.GetDryRunMetaAsync(currentYear.Id, request.Semester, targetClass.Id, uid)
                : null;

            string updatedBy = user.Identity?.Name ?? "GLV";
            string? formulaSnapshotJson = request.FormulaSnapshot != null
                ? JsonSerializer.Serialize(request.FormulaSnapshot, JsonOptions)
                : (dryMeta?.Formula != null ? JsonSerializer.Serialize(dryMeta.Formula, JsonOptions) : null);
            string actionSource = request.FromDryRun ? "STEP5_DRYRUN_COMMIT" : "STEP5_REAL";

            int committedCount = 0;
            bool createdColumn = false;
            string? txError = null;
            int txErrorStatus = StatusCodes.Status400BadRequest;

            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                committedCount = 0;
                createdColumn = false;
                txError = null;

                await using var tx = await _context.Database.BeginTransactionAsync();

                // Re-verify IsGradeLocked trong transaction
                var lockedCheck = await _context.Classes
                    .AsNoTracking()
                    .Where(c => c.Id == targetClass.Id)
                    .Select(c => (bool?)c.IsGradeLocked)
                    .FirstOrDefaultAsync();

                if (lockedCheck == true)
                {
                    txError = "Sổ điểm lớp này đã bị khóa trong lúc thao tác.";
                    txErrorStatus = StatusCodes.Status403Forbidden;
                    return;
                }

                // Tìm hoặc khởi tạo cột Chuyên cần (trường hợp chốt từ Dry-run có hệ số giả định)
                var attendanceCol = await FindEffectiveAttendanceColumnAsync(currentYear.Id, targetClass.Id, targetClass.GradeLevel, request.Semester);
                if (attendanceCol == null)
                {
                    int weightToCreate = dryMeta?.AssumedAttendanceWeight
                        ?? queueItems.FirstOrDefault()?.AttendanceColumnWeight
                        ?? 1;
                    weightToCreate = Math.Clamp(weightToCreate, 1, 5);

                    var maxIndex = await _context.GradeConfigurations
                        .Where(g => g.AcademicYearId == currentYear.Id
                                 && g.Semester == request.Semester
                                 && (g.GradeLevel == "ALL" || g.GradeLevel == targetClass.GradeLevel)
                                 && (g.ClassRoomId == null || g.ClassRoomId == targetClass.Id))
                        .MaxAsync(g => (int?)g.ColumnIndex) ?? 0;

                    attendanceCol = new GradeConfiguration
                    {
                        AcademicYearId = currentYear.Id,
                        GradeLevel = targetClass.GradeLevel,
                        ClassRoomId = targetClass.Id,
                        Semester = request.Semester,
                        ScoreType = GradeConfiguration.ScoreTypeAttendance,
                        DisplayName = "Chuyên cần",
                        WeightFactor = weightToCreate,
                        ColumnIndex = maxIndex + 1,
                        IsSacramentExam = false,
                        IsRequired = true,
                        CreatedAt = DateTime.UtcNow
                    };

                    _context.GradeConfigurations.Add(attendanceCol);
                    await _context.SaveChangesAsync();
                    createdColumn = true;
                }

                // Xác thực toàn bộ EnrollmentId thuộc đúng ClassRoomId này (chống IDOR)
                var enrollmentIds = queueItems.Select(i => i.EnrollmentId).Distinct().ToList();
                var validEnrollments = await _context.Enrollments
                    .AsNoTracking()
                    .Where(e => enrollmentIds.Contains(e.Id) && e.ClassRoomId == targetClass.Id && e.Student.IsActive)
                    .ToDictionaryAsync(e => e.Id, e => e.StudentId);

                var existingRecords = await _context.GradeRecords
                    .Where(r => enrollmentIds.Contains(r.EnrollmentId) && r.GradeConfigurationId == attendanceCol.Id)
                    .ToDictionaryAsync(r => r.EnrollmentId);

                var nowUtc = DateTime.UtcNow;
                var pendingAudits = new List<(GradeRecord Record, decimal? OldScore, RedisAttendanceReviewItemDto Item)>();

                foreach (var item in queueItems)
                {
                    if (!validEnrollments.TryGetValue(item.EnrollmentId, out var realStudentId) || realStudentId != item.StudentId)
                    {
                        continue;
                    }

                    decimal finalScore = Math.Round(Math.Clamp(item.FinalDryRunScore, 0.0m, 10.0m), 2, MidpointRounding.AwayFromZero);
                    string? note = item.IsManualOverride && !string.IsNullOrWhiteSpace(item.ManualNote)
                        ? SafeTruncate($"[Sửa tay] {item.ManualNote.Trim()}", 255)
                        : SafeTruncate(item.Breakdown, 255);

                    if (existingRecords.TryGetValue(item.EnrollmentId, out var rec))
                    {
                        decimal? oldScore = rec.Score;
                        rec.Score = finalScore;
                        rec.Note = note;
                        rec.UpdatedBy = updatedBy;
                        rec.UpdatedAt = nowUtc;
                        pendingAudits.Add((rec, oldScore, item));
                    }
                    else
                    {
                        rec = new GradeRecord
                        {
                            EnrollmentId = item.EnrollmentId,
                            GradeConfigurationId = attendanceCol.Id,
                            Score = finalScore,
                            Note = note,
                            UpdatedBy = updatedBy,
                            UpdatedAt = nowUtc
                        };
                        _context.GradeRecords.Add(rec);
                        existingRecords[item.EnrollmentId] = rec;
                        pendingAudits.Add((rec, null, item));
                    }

                    committedCount++;
                }

                // Lưu GradeRecords trước để có Id gắn vào GradeAuditLogs và bảng phụ StudentAttendanceScoreDetails
                await _context.SaveChangesAsync();

                var committedStudentIds = pendingAudits.Select(p => p.Item.StudentId).Distinct().ToList();
                var existingDetailsByStudent = committedStudentIds.Count > 0
                    ? await _context.StudentAttendanceScoreDetails
                        .Where(d => committedStudentIds.Contains(d.StudentId)
                                 && d.AcademicYearId == currentYear.Id
                                 && d.Semester == request.Semester)
                        .ToDictionaryAsync(d => d.StudentId)
                    : new Dictionary<long, StudentAttendanceScoreDetail>();

                foreach (var (rec, oldScore, item) in pendingAudits)
                {
                    _context.GradeAuditLogs.Add(new GradeAuditLog
                    {
                        GradeRecordId = rec.Id,
                        EnrollmentId = rec.EnrollmentId,
                        GradeConfigurationId = attendanceCol.Id,
                        OldScore = oldScore,
                        SuggestedScore = Math.Round(Math.Clamp(item.SuggestedScore, 0.0m, 10.0m), 2, MidpointRounding.AwayFromZero),
                        FinalScore = rec.Score ?? 0.0m,
                        IsManualOverride = item.IsManualOverride,
                        ManualNote = SafeTruncate(item.ManualNote, 255),
                        BreakdownSummary = SafeTruncate(item.Breakdown, 500),
                        FormulaSnapshotJson = formulaSnapshotJson,
                        ActionSource = actionSource,
                        UpdatedByUserId = uid > 0 ? uid : null,
                        UpdatedBy = SafeTruncate(updatedBy, 100) ?? "GLV",
                        IpAddress = SafeTruncate(ipAddress, 45),
                        CreatedAt = nowUtc
                    });

                    // Upsert chi tiết từng cột thành phần vào bảng phụ StudentAttendanceScoreDetails (khóa theo StudentId + Niên khóa + Học kỳ)
                    decimal? normClassScore = item.ClassAttendanceScore.HasValue
                        ? Math.Round(Math.Clamp(item.ClassAttendanceScore.Value, 0.0m, 10.0m), 2, MidpointRounding.AwayFromZero)
                        : null;
                    decimal? normSunMassScore = item.SundayMassAttendanceScore.HasValue
                        ? Math.Round(Math.Clamp(item.SundayMassAttendanceScore.Value, 0.0m, 10.0m), 2, MidpointRounding.AwayFromZero)
                        : null;
                    decimal? normAvgBefore = item.AttendanceAverageBeforeBonus.HasValue
                        ? Math.Round(Math.Clamp(item.AttendanceAverageBeforeBonus.Value, 0.0m, 10.0m), 2, MidpointRounding.AwayFromZero)
                        : null;
                    decimal normThuBonus = Math.Round(Math.Clamp(item.ThursdayBonusScore, 0.0m, 5.0m), 2, MidpointRounding.AwayFromZero);

                    if (existingDetailsByStudent.TryGetValue(item.StudentId, out var detail))
                    {
                        detail.EnrollmentId = rec.EnrollmentId;
                        detail.ClassRoomId = targetClass.Id;
                        detail.GradeRecordId = rec.Id;
                        detail.ClassAttendanceScore = normClassScore;
                        detail.SundayMassAttendanceScore = normSunMassScore;
                        detail.AttendanceAverageBeforeBonus = normAvgBefore;
                        detail.ThursdayBonusScore = normThuBonus;
                        detail.FinalAttendanceScore = rec.Score ?? 0.0m;
                        detail.SundayMassIncluded = item.SundayMassIncluded;
                        detail.UnexcusedRemindedOnTime = item.UnexcusedRemindedOnTime;
                        detail.IsManualOverride = item.IsManualOverride;
                        detail.ManualNote = SafeTruncate(item.ManualNote, 255);
                        detail.BreakdownSummary = SafeTruncate(item.Breakdown, 500);
                        detail.UpdatedByUserId = uid > 0 ? uid : null;
                        detail.UpdatedBy = SafeTruncate(updatedBy, 100);
                        detail.UpdatedAt = nowUtc;
                    }
                    else
                    {
                        detail = new StudentAttendanceScoreDetail
                        {
                            StudentId = item.StudentId,
                            EnrollmentId = rec.EnrollmentId,
                            AcademicYearId = currentYear.Id,
                            ClassRoomId = targetClass.Id,
                            Semester = request.Semester,
                            GradeRecordId = rec.Id,
                            ClassAttendanceScore = normClassScore,
                            SundayMassAttendanceScore = normSunMassScore,
                            AttendanceAverageBeforeBonus = normAvgBefore,
                            ThursdayBonusScore = normThuBonus,
                            FinalAttendanceScore = rec.Score ?? 0.0m,
                            SundayMassIncluded = item.SundayMassIncluded,
                            UnexcusedRemindedOnTime = item.UnexcusedRemindedOnTime,
                            IsManualOverride = item.IsManualOverride,
                            ManualNote = SafeTruncate(item.ManualNote, 255),
                            BreakdownSummary = SafeTruncate(item.Breakdown, 500),
                            UpdatedByUserId = uid > 0 ? uid : null,
                            UpdatedBy = SafeTruncate(updatedBy, 100),
                            CreatedAt = nowUtc,
                            UpdatedAt = nowUtc
                        };
                        _context.StudentAttendanceScoreDetails.Add(detail);
                        existingDetailsByStudent[item.StudentId] = detail;
                    }
                }

                await _context.SaveChangesAsync();
                await tx.CommitAsync();
            });

            if (txError != null)
            {
                return (false, txErrorStatus, txError, 0);
            }

            if (createdColumn)
            {
                await _cacheService.InvalidateGradeConfigsCacheAsync(currentYear.Id, targetClass.GradeLevel, targetClass.Id);
            }

            // Dọn sạch cả 2 namespace Redis (dryrun:* và draft:attendance_score:*) sau khi chốt lưu thành công
            await _redisReview.ClearSessionAsync(currentYear.Id, request.Semester, targetClass.Id, uid, isDryRun: true);
            await _redisReview.ClearSessionAsync(currentYear.Id, request.Semester, targetClass.Id, uid, isDryRun: false);

            _logger.LogInformation(
                "[FEAT-P6-02] Committed {Count} attendance scores to GradeRecords for ClassId={ClassId}, Semester={Semester}, Source={Source}, User={User}",
                committedCount, targetClass.Id, request.Semester, actionSource, updatedBy);

            return (true, StatusCodes.Status200OK, $"Đã chốt lưu thành công điểm Chuyên cần cho {committedCount} học sinh vào Sổ điểm và tính lại ĐTB Học kỳ!", committedCount);
        }

        /// <summary>
        /// Patch #6: Quy đổi biên ngày Việt Nam (UTC+7) sang cặp mốc UTC để truy vấn không bỏ sót Lễ sáng sớm.
        /// </summary>
        public static (DateTime StartUtc, DateTime EndUtc) ConvertVietnamDateBoundsToUtc(DateTime fromDate, DateTime toDate)
        {
            var vnStart = DateTime.SpecifyKind(fromDate.Date, DateTimeKind.Unspecified);
            var vnEnd = DateTime.SpecifyKind(toDate.Date.AddDays(1).AddMilliseconds(-1), DateTimeKind.Unspecified);

            var startUtc = TimeZoneInfo.ConvertTimeToUtc(vnStart, VietnamTimeHelper.VietnamTimeZone);
            var endUtc = TimeZoneInfo.ConvertTimeToUtc(vnEnd, VietnamTimeHelper.VietnamTimeZone);
            return (startUtc, endUtc);
        }

        public static DateTime NormalizeAttendanceRecordToVietnamDate(DateTime attendanceDate)
        {
            if (attendanceDate.Kind == DateTimeKind.Utc && attendanceDate.TimeOfDay != TimeSpan.Zero)
            {
                return VietnamTimeHelper.ToVietnamTime(attendanceDate).Date;
            }
            return attendanceDate.Date;
        }

        private sealed class GradeRecordScoreProjection
        {
            public long EnrollmentId { get; init; }
            public int GradeConfigurationId { get; init; }
            public decimal? Score { get; init; }
        }

        private async Task<List<AttendanceStudentStatsItemDto>> BuildStudentStatsListInternalAsync(
            int academicYearId,
            ClassRoom targetClass,
            int semester,
            DateTime fromDateVn,
            DateTime toDateVn,
            long userId,
            bool isDryRun)
        {
            var semConfigs = await _context.GradeConfigurations
                .AsNoTracking()
                .Where(g => g.AcademicYearId == academicYearId
                         && g.Semester == semester
                         && (g.GradeLevel == "ALL" || g.GradeLevel == targetClass.GradeLevel)
                         && (g.ClassRoomId == null || g.ClassRoomId == targetClass.Id))
                .OrderBy(g => g.ColumnIndex)
                .ToListAsync();

            var attendanceCol = SelectPreferredAttendanceColumn(semConfigs, targetClass.Id);
            var otherConfigs = semConfigs
                .Where(c => !string.Equals(c.ScoreType, GradeConfiguration.ScoreTypeAttendance, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var enrollments = await _context.Enrollments
                .AsNoTracking()
                .Where(e => e.ClassRoomId == targetClass.Id && e.Student.IsActive)
                .OrderBy(e => e.Student.StudentCode)
                .ThenBy(e => e.Student.LastName)
                .Select(e => new
                {
                    e.Id,
                    e.StudentId,
                    e.Student.StudentCode,
                    e.Student.ChristianName,
                    e.Student.FirstName,
                    e.Student.LastName
                })
                .ToListAsync();

            if (enrollments.Count == 0)
            {
                return new List<AttendanceStudentStatsItemDto>();
            }

            var currentEnrollmentIds = enrollments.Select(e => e.Id).ToList();
            var semConfigIds = semConfigs.Select(c => c.Id).ToList();

            var gradeRecords = semConfigIds.Count > 0
                ? await _context.GradeRecords
                    .AsNoTracking()
                    .Where(r => currentEnrollmentIds.Contains(r.EnrollmentId) && semConfigIds.Contains(r.GradeConfigurationId))
                    .Select(r => new GradeRecordScoreProjection
                    {
                        EnrollmentId = r.EnrollmentId,
                        GradeConfigurationId = r.GradeConfigurationId,
                        Score = r.Score
                    })
                    .ToListAsync()
                : new List<GradeRecordScoreProjection>();

            var gradeRecordsByEnrollment = gradeRecords.ToLookup(r => r.EnrollmentId);

            var studentIds = enrollments.Select(e => e.StudentId).Distinct().ToList();

            // Mã năm cũ trong StudentCodeHistories để hỗ trợ tìm kiếm theo mã cũ
            var historyLookup = (await _context.StudentCodeHistories
                .AsNoTracking()
                .Where(h => studentIds.Contains(h.StudentId))
                .Select(h => new { h.StudentId, h.OriginalCode, h.ArchivedYearCode, h.NewCode })
                .ToListAsync())
                .GroupBy(h => h.StudentId)
                .ToDictionary(
                    g => g.Key,
                    g => g.SelectMany(x => new[] { x.OriginalCode, x.ArchivedYearCode, x.NewCode })
                          .Where(s => !string.IsNullOrWhiteSpace(s))
                          .Select(s => s!)
                          .Distinct(StringComparer.OrdinalIgnoreCase)
                          .ToList());

            // Patch #6: Thống kê chuyên cần xuyên lớp (chuyển lớp giữa học kỳ) theo (StudentId, AcademicYearId)
            var allYearEnrollmentLinks = await _context.Enrollments
                .AsNoTracking()
                .Where(e => studentIds.Contains(e.StudentId) && e.AcademicYearId == academicYearId)
                .Select(e => new { e.Id, e.StudentId })
                .ToListAsync();

            var allEnrollmentIds = allYearEnrollmentLinks.Select(x => x.Id).ToList();
            var enrollmentToStudent = allYearEnrollmentLinks.ToDictionary(x => x.Id, x => x.StudentId);

            // Truy vấn rộng hơn 1 ngày rồi lọc chính xác theo ngày nghiệp vụ Việt Nam (UTC+7)
            var queryStart = DateTime.SpecifyKind(fromDateVn.Date.AddDays(-1), DateTimeKind.Utc);
            var queryEnd = DateTime.SpecifyKind(toDateVn.Date.AddDays(2), DateTimeKind.Utc);

            var rawAttendances = await _context.Attendances
                .AsNoTracking()
                .Where(a => allEnrollmentIds.Contains(a.EnrollmentId)
                         && a.AttendanceDate >= queryStart
                         && a.AttendanceDate <= queryEnd)
                .Select(a => new
                {
                    a.EnrollmentId,
                    a.AttendanceDate,
                    a.DayOfWeek,
                    a.AttendedMass,
                    a.MassStatus,
                    a.ClassAttended,
                    a.ClassStatus
                })
                .ToListAsync();

            var filteredAttendances = rawAttendances
                .Where(a =>
                {
                    var vnDate = NormalizeAttendanceRecordToVietnamDate(a.AttendanceDate);
                    return vnDate >= fromDateVn.Date && vnDate <= toDateVn.Date;
                })
                .ToList();

            var attendancesByStudent = filteredAttendances
                .Where(a => enrollmentToStudent.ContainsKey(a.EnrollmentId))
                .GroupBy(a => enrollmentToStudent[a.EnrollmentId])
                .ToDictionary(g => g.Key, g => g.ToList());

            int totalSundaySessions = filteredAttendances
                .Where(a => a.DayOfWeek == DayOfWeek.Sunday)
                .Select(a => NormalizeAttendanceRecordToVietnamDate(a.AttendanceDate))
                .Distinct()
                .Count();

            // Đọc hàng đợi Bước 5 hiện tại trên Redis
            var queue = await _redisReview.GetReviewQueueAsync(academicYearId, semester, targetClass.Id, userId, isDryRun);
            var queuedStudentIds = queue.Select(q => q.StudentId).ToHashSet();

            // Kiểm tra tùy chọn bỏ qua tuần đầu (excludeBeforeDate) riêng cho Lễ Chúa Nhật trong công thức hiệu lực
            DateTime? sundayMassStartDateVn = null;
            if (_formulaConfigService != null)
            {
                var effConfig = await _context.AttendanceFormulaConfigs
                    .AsNoTracking()
                    .Where(c => c.AcademicYearId == academicYearId
                             && c.Semester == semester
                             && ((c.ScopeType == AttendanceFormulaScopeType.ClassCustom && c.ClassId == targetClass.Id)
                                 || (c.ScopeType == AttendanceFormulaScopeType.ParishSample && c.ClassId == null)))
                    .OrderByDescending(c => c.ScopeType == AttendanceFormulaScopeType.ClassCustom)
                    .Select(c => c.FormulaJson)
                    .FirstOrDefaultAsync();

                if (!string.IsNullOrWhiteSpace(effConfig))
                {
                    try
                    {
                        var parsed = JsonSerializer.Deserialize<AttendanceHybridFormulaDto>(effConfig, JsonOptions);
                        var exclStr = parsed?.ParishRule?.SundayMassRule?.ExcludeBeforeDate;
                        if (!string.IsNullOrWhiteSpace(exclStr)
                            && DateTime.TryParseExact(exclStr.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedExcl))
                        {
                            sundayMassStartDateVn = parsedExcl.Date;
                        }
                    }
                    catch
                    {
                        // Bỏ qua nếu JSON không hợp lệ
                    }
                }
            }

            // Đọc chi tiết cột thành phần đã lưu trong bảng phụ StudentAttendanceScoreDetails (theo StudentId + Niên khóa + Học kỳ)
            var savedDetailsByStudent = studentIds.Count > 0
                ? await _context.StudentAttendanceScoreDetails
                    .AsNoTracking()
                    .Where(d => studentIds.Contains(d.StudentId)
                             && d.AcademicYearId == academicYearId
                             && d.Semester == semester)
                    .ToDictionaryAsync(d => d.StudentId)
                : new Dictionary<long, StudentAttendanceScoreDetail>();

            var result = new List<AttendanceStudentStatsItemDto>(enrollments.Count);
            foreach (var e in enrollments)
            {
                var recordMap = new Dictionary<int, decimal?>();
                foreach (var r in gradeRecordsByEnrollment[e.Id])
                {
                    recordMap[r.GradeConfigurationId] = r.Score;
                }
                decimal? existingAttendanceScore = null;
                if (attendanceCol != null && recordMap.TryGetValue(attendanceCol.Id, out var sc))
                {
                    existingAttendanceScore = sc;
                }

                var counters = new StudentAttendanceCountersDto();
                int sundayClassPresentCount = 0;

                if (attendancesByStudent.TryGetValue(e.StudentId, out var stAtts))
                {
                    // Gom theo từng ngày (nếu chuyển lớp có bản ghi ở 2 enrollment cùng ngày thì ưu tiên bản ghi có mặt)
                    var dedupByDate = stAtts
                        .GroupBy(a => NormalizeAttendanceRecordToVietnamDate(a.AttendanceDate))
                        .Select(g => g
                            .OrderByDescending(x => x.AttendedMass)
                            .ThenByDescending(x => x.ClassAttended)
                            .First())
                        .ToList();

                    foreach (var a in dedupByDate)
                    {
                        if (a.DayOfWeek == DayOfWeek.Thursday)
                        {
                            if (a.AttendedMass && (a.MassStatus == AttendanceStatus.Present || a.MassStatus == AttendanceStatus.LinedUp || a.MassStatus == AttendanceStatus.Late))
                            {
                                counters.ThursdayMassPresent++;
                            }
                            else
                            {
                                counters.ThursdayMassAbsent++;
                            }
                        }
                        else if (a.DayOfWeek == DayOfWeek.Sunday)
                        {
                            var vnDay = NormalizeAttendanceRecordToVietnamDate(a.AttendanceDate);
                            bool countForSundayMass = !sundayMassStartDateVn.HasValue || vnDay >= sundayMassStartDateVn.Value;

                            if (countForSundayMass)
                            {
                                // Lễ Chúa Nhật (tách riêng Xếp hàng LINED_UP và Có mặt PRESENT)
                                if (a.MassStatus == AttendanceStatus.LinedUp)
                                {
                                    counters.SundayMassLinedUp++;
                                }
                                else if (a.MassStatus == AttendanceStatus.Present)
                                {
                                    counters.SundayMassPresent++;
                                }
                                else if (a.MassStatus == AttendanceStatus.Late)
                                {
                                    counters.SundayMassLate++;
                                }
                                else if (a.MassStatus == AttendanceStatus.AbsentPermitted)
                                {
                                    counters.SundayMassAbsentExcused++;
                                }
                                else
                                {
                                    counters.SundayMassAbsentUnexcused++;
                                }
                            }

                            // Học Giáo lý Chúa Nhật
                            if (a.ClassStatus == AttendanceStatus.Present || a.ClassStatus == AttendanceStatus.LinedUp)
                            {
                                counters.SundayClassPresent++;
                                sundayClassPresentCount++;
                            }
                            else if (a.ClassStatus == AttendanceStatus.Late)
                            {
                                counters.SundayClassLate++;
                                sundayClassPresentCount++;
                            }
                            else if (a.ClassStatus == AttendanceStatus.AbsentPermitted)
                            {
                                counters.SundayClassAbsentExcused++;
                            }
                            else
                            {
                                counters.SundayClassAbsentUnexcused++;
                            }
                        }
                    }
                }

                double combinedRate = totalSundaySessions > 0
                    ? Math.Min(100.0, Math.Round((sundayClassPresentCount / (double)totalSundaySessions) * 100.0, 1))
                    : 100.0;

                var otherScores = otherConfigs.Select(cfg => new StudentComponentScoreItemDto
                {
                    GradeConfigurationId = cfg.Id,
                    DisplayName = cfg.DisplayName,
                    ScoreType = cfg.ScoreType,
                    WeightFactor = cfg.WeightFactor,
                    Score = recordMap.TryGetValue(cfg.Id, out var val) ? val : null
                }).ToList();

                string fullName = $"{e.FirstName} {e.LastName}".Trim();
                string displayName = $"{e.ChristianName} {fullName}".Trim();

                savedDetailsByStudent.TryGetValue(e.StudentId, out var savedDetail);
                if (savedDetail != null)
                {
                    counters.SundayClassUnexcusedRemindedOnTime = savedDetail.UnexcusedRemindedOnTime;
                }

                result.Add(new AttendanceStudentStatsItemDto
                {
                    StudentId = e.StudentId,
                    EnrollmentId = e.Id,
                    StudentCode = e.StudentCode,
                    HistoricalCodes = historyLookup.TryGetValue(e.StudentId, out var hcs) ? hcs : new List<string>(),
                    ChristianName = e.ChristianName,
                    FullName = fullName,
                    DisplayName = displayName,
                    ExistingDbAttendanceScore = existingAttendanceScore,
                    ExistingDbClassScore = savedDetail?.ClassAttendanceScore,
                    ExistingDbSundayMassScore = savedDetail?.SundayMassAttendanceScore,
                    ExistingDbThursdayBonusScore = savedDetail?.ThursdayBonusScore,
                    ExistingDbIsManualOverride = savedDetail?.IsManualOverride ?? false,
                    ExistingDbManualNote = savedDetail?.ManualNote,
                    ExistingDbUnexcusedRemindedOnTime = savedDetail?.UnexcusedRemindedOnTime ?? false,
                    HasExistingDbScore = existingAttendanceScore.HasValue,
                    IsInReviewQueue = queuedStudentIds.Contains(e.StudentId),
                    Stats = counters,
                    OtherScores = otherScores,
                    CombinedAttendanceRate = combinedRate
                });
            }

            return result;
        }

        private async Task<(decimal? TempAverage, string TempRank)> ComputePreviewSemesterAverageAsync(
            int academicYearId,
            ClassRoom targetClass,
            int semester,
            Enrollment enrollment,
            decimal candidateAttendanceScore,
            int candidateWeight)
        {
            var semConfigs = await _context.GradeConfigurations
                .AsNoTracking()
                .Where(g => g.AcademicYearId == academicYearId
                         && g.Semester == semester
                         && (g.GradeLevel == "ALL" || g.GradeLevel == targetClass.GradeLevel)
                         && (g.ClassRoomId == null || g.ClassRoomId == targetClass.Id))
                .ToListAsync();

            var recordMap = enrollment.GradeRecords.ToDictionary(r => r.GradeConfigurationId, r => r.Score);
            var otherScores = semConfigs
                .Where(c => !string.Equals(c.ScoreType, GradeConfiguration.ScoreTypeAttendance, StringComparison.OrdinalIgnoreCase))
                .Select(c => new StudentComponentScoreItemDto
                {
                    GradeConfigurationId = c.Id,
                    DisplayName = c.DisplayName,
                    ScoreType = c.ScoreType,
                    WeightFactor = c.WeightFactor,
                    Score = recordMap.TryGetValue(c.Id, out var val) ? val : null
                })
                .ToList();

            return ComputePreviewFromOtherScores(otherScores, candidateAttendanceScore, candidateWeight, 100.0, targetClass.GradeLevel, semester);
        }

        private (decimal? TempAverage, string TempRank) ComputePreviewFromOtherScores(
            List<StudentComponentScoreItemDto> otherScores,
            decimal candidateAttendanceScore,
            int candidateWeight,
            double combinedAttendanceRate,
            string gradeLevel,
            int semester)
        {
            const int virtualAttendanceId = -999;
            var configs = new List<GradeConfiguration>();
            var scoreDict = new Dictionary<int, decimal?>();

            foreach (var s in otherScores)
            {
                configs.Add(new GradeConfiguration
                {
                    Id = s.GradeConfigurationId,
                    Semester = semester,
                    ScoreType = s.ScoreType,
                    DisplayName = s.DisplayName,
                    WeightFactor = s.WeightFactor
                });
                scoreDict[s.GradeConfigurationId] = s.Score;
            }

            configs.Add(new GradeConfiguration
            {
                Id = virtualAttendanceId,
                Semester = semester,
                ScoreType = GradeConfiguration.ScoreTypeAttendance,
                DisplayName = "Chuyên cần",
                WeightFactor = Math.Clamp(candidateWeight, 1, 5)
            });
            scoreDict[virtualAttendanceId] = candidateAttendanceScore;

            var avg = _gradeCalc.CalculateSemesterAverage(scoreDict, configs, requireAttendanceColumn: true);
            var (rank, _) = _gradeCalc.EvaluateStudent(avg, combinedAttendanceRate, gradeLevel, semester);
            return (avg, rank);
        }

        private async Task<GradeConfiguration?> FindEffectiveAttendanceColumnAsync(
            int academicYearId,
            int classId,
            string gradeLevel,
            int semester)
        {
            var candidates = await _context.GradeConfigurations
                .AsNoTracking()
                .Where(g => g.AcademicYearId == academicYearId
                         && g.Semester == semester
                         && g.ScoreType == GradeConfiguration.ScoreTypeAttendance
                         && (g.ClassRoomId == classId
                             || (g.ClassRoomId == null && (g.GradeLevel == "ALL" || g.GradeLevel == gradeLevel))))
                .ToListAsync();

            return SelectPreferredAttendanceColumn(candidates, classId);
        }

        private static GradeConfiguration? SelectPreferredAttendanceColumn(List<GradeConfiguration> configs, int classId)
        {
            return configs
                .Where(c => string.Equals(c.ScoreType, GradeConfiguration.ScoreTypeAttendance, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(c => c.ClassRoomId == classId)
                .ThenBy(c => c.ColumnIndex)
                .FirstOrDefault();
        }

        private static (DateTime FromDate, DateTime ToDate) GetDefaultSemesterRange(AcademicYear year, int semester)
        {
            var start = year.StartDate.Date;
            var end = year.EndDate.Date;
            if (end <= start)
            {
                start = new DateTime(VietnamTimeHelper.Today.Year, 9, 1);
                end = start.AddMonths(9);
            }

            var mid = start.AddDays((end - start).TotalDays / 2.0).Date;
            return semester == 1
                ? (start, mid)
                : (mid.AddDays(1), end);
        }

        private static AttendanceHybridFormulaDto ResolveEffectiveFormula(
            AttendanceGradingConfig? dbConfig,
            RedisDryRunMetaDto? dryMeta,
            int weight)
        {
            if (dryMeta?.Formula != null)
            {
                if ((string.Equals(dryMeta.Formula.FormulaMode, AttendanceFormulaModes.ParishStandard, StringComparison.OrdinalIgnoreCase) && dryMeta.Formula.ParishRule != null)
                    || dryMeta.Formula.Criteria.Count > 0)
                {
                    dryMeta.Formula.AttendanceColumnWeight = weight;
                    return dryMeta.Formula;
                }
            }

            if (dbConfig != null && !string.IsNullOrWhiteSpace(dbConfig.FormulaJson))
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<AttendanceHybridFormulaDto>(dbConfig.FormulaJson, JsonOptions);
                    if (parsed != null && ((string.Equals(parsed.FormulaMode, AttendanceFormulaModes.ParishStandard, StringComparison.OrdinalIgnoreCase) && parsed.ParishRule != null)
                        || parsed.Criteria.Count > 0))
                    {
                        parsed.AttendanceColumnWeight = weight;
                        return parsed;
                    }
                }
                catch
                {
                    // Fallback về công thức mặc định nếu JSON cũ lỗi
                }
            }

            return AttendanceHybridFormulaDto.CreateDefault(weight);
        }

        private static string NormalizeSearchText(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            var normalized = input.Trim().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(normalized.Length);
            foreach (var c in normalized)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(c);
                }
            }
            return sb.ToString()
                .Normalize(NormalizationForm.FormC)
                .Replace('đ', 'd')
                .Replace('Đ', 'D')
                .ToLowerInvariant();
        }

        private static string? SafeTruncate(string? value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var trimmed = value.Trim();
            return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
        }
    }
}
