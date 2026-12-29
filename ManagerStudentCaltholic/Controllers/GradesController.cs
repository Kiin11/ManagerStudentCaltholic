using System.Security.Claims;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.ViewModels;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ManagerStudentCaltholic.Controllers
{
    [Authorize(Roles = RoleGroups.Staff)]
    public class GradesController : Controller
    {
        private readonly ParishDbContext _context;
        private readonly IGradeCalculationService _gradeService;
        private readonly ILogger<GradesController> _logger;
        private readonly ICacheService _cacheService;
        private readonly IClassEvaluationService _classEvaluationService;
        private readonly IAttendanceScoreReviewService _attendanceReviewService;
        private readonly IAttendanceFormulaConfigService? _attendanceFormulaConfigService;

        public GradesController(
            ParishDbContext context,
            IGradeCalculationService gradeService,
            ILogger<GradesController> logger,
            ICacheService cacheService,
            IClassEvaluationService classEvaluationService,
            IAttendanceScoreReviewService attendanceReviewService,
            IAttendanceFormulaConfigService? attendanceFormulaConfigService = null)
        {
            _context = context;
            _gradeService = gradeService;
            _logger = logger;
            _cacheService = cacheService;
            _classEvaluationService = classEvaluationService;
            _attendanceReviewService = attendanceReviewService;
            _attendanceFormulaConfigService = attendanceFormulaConfigService;
        }

        private long CurrentUserId
        {
            get
            {
                var str = User.FindFirstValue(ClaimTypes.NameIdentifier);
                return long.TryParse(str, out var id) ? id : 0;
            }
        }

        private bool IsLeadership =>
            User.IsInRole(UserRole.Admin) ||
            User.IsInRole(UserRole.SpiritualDirector) ||
            User.IsInRole(UserRole.ExecutiveBoard);

        private async Task<bool> HasAccessToClassAsync(ClassRoom targetClass)
        {
            if (IsLeadership) return true;

            // TASK-02.3: Chặn tuyệt đối GLV Dự Bị truy cập / sửa điểm các lớp Ca Chiều (IDOR)
            if (User.IsInRole(UserRole.ProbationaryTeacher) &&
                GradeLevel.IsAfternoonSession(targetClass.Session, targetClass.GradeLevel))
            {
                return false;
            }

            bool isCurrentYear = targetClass.AcademicYear != null
                ? targetClass.AcademicYear.IsCurrent
                : await _context.AcademicYears
                    .AsNoTracking()
                    .AnyAsync(y => y.Id == targetClass.AcademicYearId && y.IsCurrent);

            if (!isCurrentYear)
                return false;

            if (User.IsInRole(UserRole.BranchHead))
            {
                var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;
                if (string.IsNullOrWhiteSpace(managedGrade))
                    return false;

                return string.Equals(targetClass.GradeLevel.Trim(), managedGrade.Trim(), StringComparison.OrdinalIgnoreCase);
            }

            var uid = CurrentUserId;
            if (uid <= 0) return false;

            return await _context.ClassTeachers
                .AsNoTracking()
                .AnyAsync(ct => ct.ClassRoomId == targetClass.Id
                             && ct.UserId == uid
                             && ct.AcademicYearId == targetClass.AcademicYearId
                             && ct.ClassRoom.AcademicYear.IsCurrent);
        }

        private sealed class GradeRecordCellProjection
        {
            public long EnrollmentId { get; init; }
            public int GradeConfigurationId { get; init; }
            public decimal? Score { get; init; }
        }

        /// <summary>
        /// 1. GET: /Grades/Index?classId=...&semester=1
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Index(int? classId, int semester = 1)
        {
            var currentYear = await _context.AcademicYears
                .AsNoTracking()
                .FirstOrDefaultAsync(y => y.IsCurrent);

            if (currentYear == null)
            {
                TempData["ErrorMessage"] = "Chưa có niên khóa nào được kích hoạt.";
                return RedirectToAction("Index", "Home");
            }

            var classesQuery = _context.Classes.Where(c => c.AcademicYearId == currentYear.Id);

            if (IsLeadership)
            {
                // Xem toàn bộ lớp
            }
            else if (User.IsInRole(UserRole.BranchHead))
            {
                var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;

                // SEC-08 FIX (Fail-Closed): Trưởng khối bắt buộc phải có ManagedGradeLevel hợp lệ
                if (!string.IsNullOrWhiteSpace(managedGrade))
                {
                    var normalizedGrade = managedGrade.Trim();
                    classesQuery = classesQuery.Where(c => c.GradeLevel == normalizedGrade);
                }
                else
                {
                    classesQuery = classesQuery.Where(_ => false);
                }
            }
            else if (User.IsInRole(UserRole.ProbationaryTeacher))
            {
                // TASK-02.3: GLV Dự Bị chỉ được phép truy cập các lớp được phân công thuộc Ca Sáng trong niên khóa hiện hành
                var uid = CurrentUserId;
                classesQuery = classesQuery.Where(c =>
                    c.ClassTeachers.Any(ct => ct.UserId == uid && ct.AcademicYearId == currentYear.Id) &&
                    c.Session != GradeLevel.SessionAfternoon &&
                    c.GradeLevel != GradeLevel.BaoDong &&
                    c.GradeLevel != GradeLevel.DuBi &&
                    c.GradeLevel != GradeLevel.DuBiCode);
            }
            else
            {
                var uid = CurrentUserId;
                classesQuery = classesQuery.Where(c => c.ClassTeachers.Any(ct => ct.UserId == uid && ct.AcademicYearId == currentYear.Id));
            }

            var allowedClasses = await classesQuery
                .OrderBy(c => c.GradeLevel)
                .ThenBy(c => c.Name)
                .AsNoTracking()
                .ToListAsync();

            if (!IsLeadership && User.IsInRole(UserRole.ProbationaryTeacher))
            {
                allowedClasses = allowedClasses
                    .Where(c => !GradeLevel.IsAfternoonSession(c.Session, c.GradeLevel))
                    .ToList();
            }

            if (!allowedClasses.Any())
            {
                ViewBag.Classes = allowedClasses;
                ViewBag.CurrentSemester = semester;
                ViewBag.NoAccessReason = "Bạn chưa được phân công giảng dạy lớp nào trong niên khóa hiện hành.";
                return View(new ClassGradeMatrixViewModel { CurrentSemester = semester });
            }

            int targetClassId = classId ?? allowedClasses.First().Id;
            var targetClass = allowedClasses.FirstOrDefault(c => c.Id == targetClassId);
            if (targetClass == null)
            {
                return Forbid();
            }

            ViewBag.Classes = allowedClasses;
            ViewBag.SelectedClassId = targetClass.Id;
            ViewBag.CurrentSemester = semester;

            // Lấy toàn bộ cấu hình cột điểm của lớp trong năm học
            var allYearConfigs = await _cacheService.GetOrSetAsync(
                CacheKeys.GradeConfigsByClass(currentYear.Id, targetClass.GradeLevel, targetClass.Id),
                async () => await _context.GradeConfigurations
                    .Where(g => g.AcademicYearId == currentYear.Id &&
                                (g.GradeLevel == "ALL" || g.GradeLevel == targetClass.GradeLevel) &&
                                (g.ClassRoomId == null || g.ClassRoomId == targetClass.Id))
                    .OrderBy(g => g.Semester)
                    .ThenBy(g => g.ColumnIndex)
                    .AsNoTracking()
                    .ToListAsync(),
                TimeSpan.FromHours(3));

            var displayColumns = semester == 0
                ? allYearConfigs
                : allYearConfigs.Where(g => g.Semester == semester).ToList();

            var hk1Configs = allYearConfigs.Where(g => g.Semester == 1).ToList();
            var hk2Configs = allYearConfigs.Where(g => g.Semester == 2).ToList();

            var displayColIds = displayColumns.Select(c => c.Id).ToHashSet();
            var hk1ConfigIds = hk1Configs.Select(c => c.Id).ToHashSet();
            var hk2ConfigIds = hk2Configs.Select(c => c.Id).ToHashSet();
            var allYearConfigIds = allYearConfigs.Select(c => c.Id).ToList();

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

            var enrollmentIds = enrollments.Select(e => e.Id).ToList();

            var gradeRecords = (enrollmentIds.Count > 0 && allYearConfigIds.Count > 0)
                ? await _context.GradeRecords
                    .AsNoTracking()
                    .Where(r => enrollmentIds.Contains(r.EnrollmentId) && allYearConfigIds.Contains(r.GradeConfigurationId))
                    .Select(r => new GradeRecordCellProjection
                    {
                        EnrollmentId = r.EnrollmentId,
                        GradeConfigurationId = r.GradeConfigurationId,
                        Score = r.Score
                    })
                    .ToListAsync()
                : new List<GradeRecordCellProjection>();

            var gradeRecordsByEnrollment = gradeRecords.ToLookup(r => r.EnrollmentId);

            int totalSessions = 0;
            Dictionary<long, int> presentCountByEnrollment;

            if (enrollmentIds.Count > 0)
            {
                var sundayAttendancesQuery = _context.Attendances
                    .AsNoTracking()
                    .Where(a => enrollmentIds.Contains(a.EnrollmentId) && a.DayOfWeek == DayOfWeek.Sunday);

                totalSessions = await sundayAttendancesQuery
                    .Select(a => a.AttendanceDate.Date)
                    .Distinct()
                    .CountAsync();

                presentCountByEnrollment = totalSessions > 0
                    ? await sundayAttendancesQuery
                        .Where(a => a.ClassAttended &&
                            (a.ClassStatus == AttendanceStatus.Present ||
                             a.ClassStatus == AttendanceStatus.Late ||
                             a.ClassStatus == AttendanceStatus.LinedUp))
                        .GroupBy(a => a.EnrollmentId)
                        .Select(g => new { EnrollmentId = g.Key, PresentCount = g.Count() })
                        .ToDictionaryAsync(x => x.EnrollmentId, x => x.PresentCount)
                    : new Dictionary<long, int>();
            }
            else
            {
                presentCountByEnrollment = new Dictionary<long, int>();
            }

            var rows = enrollments.Select(e =>
            {
                var scoreDict = new Dictionary<int, decimal?>();
                var hk1Dict = new Dictionary<int, decimal?>();
                var hk2Dict = new Dictionary<int, decimal?>();

                foreach (var r in gradeRecordsByEnrollment[e.Id])
                {
                    if (displayColIds.Contains(r.GradeConfigurationId))
                        scoreDict[r.GradeConfigurationId] = r.Score;
                    if (hk1ConfigIds.Contains(r.GradeConfigurationId))
                        hk1Dict[r.GradeConfigurationId] = r.Score;
                    if (hk2ConfigIds.Contains(r.GradeConfigurationId))
                        hk2Dict[r.GradeConfigurationId] = r.Score;
                }

                var presentCount = presentCountByEnrollment.GetValueOrDefault(e.Id, 0);
                var attRate = totalSessions > 0
                    ? Math.Min(100.0, Math.Round((presentCount / (double)totalSessions) * 100.0, 1))
                    : 100.0;

                var sem1Avg = _gradeService.CalculateSemesterAverage(hk1Dict, hk1Configs, requireAttendanceColumn: true);
                var sem2Avg = _gradeService.CalculateSemesterAverage(hk2Dict, hk2Configs, requireAttendanceColumn: true);
                var yearAvg = _gradeService.CalculateYearAverage(sem1Avg, sem2Avg);

                bool isMissingAttendance = semester switch
                {
                    1 => !_gradeService.HasAttendanceScorePresent(hk1Dict, hk1Configs),
                    2 => !_gradeService.HasAttendanceScorePresent(hk2Dict, hk2Configs),
                    _ => !_gradeService.HasAttendanceScorePresent(hk1Dict, hk1Configs) && !_gradeService.HasAttendanceScorePresent(hk2Dict, hk2Configs)
                };

                decimal? activeAvg = semester switch
                {
                    1 => sem1Avg,
                    2 => sem2Avg,
                    _ => yearAvg
                };

                var (rank, eligible) = _gradeService.EvaluateStudent(activeAvg, attRate, targetClass.GradeLevel, semester);
                if (isMissingAttendance && !activeAvg.HasValue)
                {
                    rank = "Chưa đủ cột (Thiếu Chuyên cần)";
                }

                return new StudentGradeRowItem
                {
                    EnrollmentId = e.Id,
                    StudentId = e.StudentId,
                    StudentCode = e.StudentCode,
                    ChristianName = e.ChristianName,
                    FullName = $"{e.FirstName} {e.LastName}".Trim(),
                    Scores = scoreDict,
                    Semester1Average = sem1Avg,
                    Semester2Average = sem2Avg,
                    SemesterAverage = activeAvg,
                    YearAverage = yearAvg,
                    IsMissingAttendanceScore = isMissingAttendance,
                    AttendanceRate = attRate,
                    AcademicRank = rank,
                    IsEligibleForSacrament = eligible
                };
            }).ToList();

            bool canAccessAttendanceReview = await _attendanceReviewService.CanAccessClassAsync(User, targetClass.Id, currentYear.Id);
            bool hasAttColumnCurrentSem = (semester == 0 ? allYearConfigs : displayColumns)
                .Any(c => string.Equals(c.ScoreType, GradeConfiguration.ScoreTypeAttendance, StringComparison.OrdinalIgnoreCase));

            var viewModel = new ClassGradeMatrixViewModel
            {
                ClassId = targetClass.Id,
                ClassName = targetClass.Name,
                GradeLevel = targetClass.GradeLevel,
                AcademicYearId = currentYear.Id,
                AcademicYearName = currentYear.Name,
                CurrentSemester = semester,
                IsLocked = targetClass.IsGradeLocked,
                CanAccessAttendanceScoreReview = canAccessAttendanceReview,
                HasAttendanceColumnInCurrentSemester = hasAttColumnCurrentSem,
                Columns = displayColumns,
                Rows = rows,
                EvaluationAction = await _classEvaluationService.GetClassEvaluationHeaderAsync(targetClassId)
            };

            return View(viewModel);
        }

        /// <summary>
        /// 2. POST: /Grades/SaveSingleCell (Lưu Ajax tức thì từng ô & trả về ĐTB mới)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveSingleCell([FromBody] SaveGradeItemDto dto)
        {
            if (dto == null || !ModelState.IsValid || dto.EnrollmentId <= 0 || dto.GradeConfigurationId <= 0)
            {
                return BadRequest(new { success = false, message = "Dữ liệu điểm không hợp lệ." });
            }

            if (dto.Score.HasValue && (dto.Score.Value < 0.00m || dto.Score.Value > 10.00m))
            {
                return BadRequest(new { success = false, message = "Điểm số phải từ 0.00 đến 10.00." });
            }

            if (!string.IsNullOrEmpty(dto.Note) && dto.Note.Length > 255)
            {
                return BadRequest(new { success = false, message = "Ghi chú không được vượt quá 255 ký tự." });
            }

            var linkedStudentId = await StaffSelfActionGuard.GetLinkedStudentIdAsync(_context, _cacheService, CurrentUserId);
            var currentUser = User.Identity?.Name ?? "GLV";
            decimal? normalizedScore = dto.Score.HasValue
                ? Math.Round(dto.Score.Value, 2, MidpointRounding.AwayFromZero)
                : null;
            string? normalizedNote = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim();

            var strategy = _context.Database.CreateExecutionStrategy();
            IActionResult? earlyResult = null;
            int savedSemester = 1;
            List<GradeConfiguration> allYearConfigs = new();

            await strategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var transaction = await _context.Database.BeginTransactionAsync();

                var enrollmentInfo = await _context.Enrollments
                    .AsNoTracking()
                    .Where(e => e.Id == dto.EnrollmentId)
                    .Select(e => new
                    {
                        e.Id,
                        e.StudentId,
                        e.ClassRoomId,
                        ClassRoom = e.ClassRoom == null ? null : new ClassRoom
                        {
                            Id = e.ClassRoom.Id,
                            GradeLevel = e.ClassRoom.GradeLevel,
                            Session = e.ClassRoom.Session,
                            AcademicYearId = e.ClassRoom.AcademicYearId,
                            IsGradeLocked = e.ClassRoom.IsGradeLocked,
                            AcademicYear = e.ClassRoom.AcademicYear
                        }
                    })
                    .FirstOrDefaultAsync();

                if (enrollmentInfo == null)
                {
                    earlyResult = BadRequest(new { success = false, message = "Không tìm thấy học sinh." });
                    return;
                }

                var targetClass = enrollmentInfo.ClassRoom;
                if (targetClass == null)
                {
                    earlyResult = BadRequest(new { success = false, message = "Không tìm thấy thông tin lớp học." });
                    return;
                }

                if (!await HasAccessToClassAsync(targetClass))
                {
                    earlyResult = StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền thao tác sổ điểm lớp này." });
                    return;
                }

                if (StaffSelfActionGuard.IsSelfStudentAction(linkedStudentId, enrollmentInfo.StudentId))
                {
                    earlyResult = StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Không được phép tự nhập hoặc sửa điểm cho chính mình." });
                    return;
                }

                if (targetClass.AcademicYear == null || !targetClass.AcademicYear.IsCurrent)
                {
                    earlyResult = BadRequest(new { success = false, message = "Chỉ được phép thao tác sổ điểm thuộc niên khóa hiện hành." });
                    return;
                }

                if (targetClass.IsGradeLocked)
                {
                    earlyResult = StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Sổ điểm lớp này đã bị khóa bởi Ban Điều Hành!" });
                    return;
                }

                allYearConfigs = await _cacheService.GetOrSetAsync(
                    CacheKeys.GradeConfigsByClass(targetClass.AcademicYearId, targetClass.GradeLevel, targetClass.Id),
                    async () => await _context.GradeConfigurations
                        .Where(g => g.AcademicYearId == targetClass.AcademicYearId &&
                                    (g.GradeLevel == "ALL" || g.GradeLevel == targetClass.GradeLevel) &&
                                    (g.ClassRoomId == null || g.ClassRoomId == targetClass.Id))
                        .OrderBy(g => g.Semester)
                        .ThenBy(g => g.ColumnIndex)
                        .AsNoTracking()
                        .ToListAsync(),
                    TimeSpan.FromHours(3));

                // SEC-NEW-05 FIX: Chặn truyền GradeConfigurationId của lớp khác hoặc niên khóa khác
                var config = allYearConfigs.FirstOrDefault(g => g.Id == dto.GradeConfigurationId);
                if (config == null)
                {
                    earlyResult = BadRequest(new { success = false, message = "Cột điểm không tồn tại hoặc không thuộc phạm vi lớp học này." });
                    return;
                }

                // FEAT-P6-02: Cột điểm Chuyên cần không được nhập trực tiếp trên Sổ điểm -> bắt buộc chuyển sang màn hình Xem xét điểm Chuyên cần
                if (string.Equals(config.ScoreType, GradeConfiguration.ScoreTypeAttendance, StringComparison.OrdinalIgnoreCase))
                {
                    earlyResult = BadRequest(new
                    {
                        success = false,
                        message = "Cột điểm Chuyên cần không được nhập trực tiếp trên Sổ điểm. Vui lòng chuyển sang màn hình Xem xét điểm Chuyên cần để thay đổi.",
                        redirectUrl = $"/Grades/AttendanceScoreReview?classId={targetClass.Id}&semester={config.Semester}"
                    });
                    return;
                }

                var record = await _context.GradeRecords
                    .FirstOrDefaultAsync(r => r.EnrollmentId == dto.EnrollmentId && r.GradeConfigurationId == dto.GradeConfigurationId);

                if (record == null)
                {
                    record = new GradeRecord
                    {
                        EnrollmentId = dto.EnrollmentId,
                        GradeConfigurationId = dto.GradeConfigurationId,
                        Score = normalizedScore,
                        Note = normalizedNote,
                        UpdatedBy = currentUser,
                        UpdatedAt = DateTime.UtcNow
                    };
                    _context.GradeRecords.Add(record);
                }
                else
                {
                    record.Score = normalizedScore;
                    record.Note = normalizedNote;
                    record.UpdatedBy = currentUser;
                    record.UpdatedAt = DateTime.UtcNow;
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                savedSemester = config.Semester;
            });

            if (earlyResult != null)
            {
                return earlyResult;
            }

            // Tính lại Điểm Trung Bình Học kỳ tức thì từ danh sách cấu hình đã nạp qua cache
            var semConfigs = allYearConfigs.Where(g => g.Semester == savedSemester).ToList();

            var semConfigIds = semConfigs.Select(c => c.Id).ToList();
            var studentScores = await _context.GradeRecords
                .AsNoTracking()
                .Where(r => r.EnrollmentId == dto.EnrollmentId && semConfigIds.Contains(r.GradeConfigurationId))
                .ToDictionaryAsync(r => r.GradeConfigurationId, r => r.Score);

            // FEAT-P6-02 (Patch #7): Tính lại ĐTB Học kỳ tức thì (tự kế thừa cột Chuyên cần đã lưu; thiếu cột/điểm Chuyên cần -> null)
            var newAvg = _gradeService.CalculateSemesterAverage(studentScores, semConfigs, requireAttendanceColumn: true);
            bool missingAttendance = !_gradeService.HasAttendanceScorePresent(studentScores, semConfigs);

            return Json(new
            {
                success = true,
                score = normalizedScore,
                semesterAverage = newAvg.HasValue ? newAvg.Value.ToString("0.00") : "---",
                missingAttendance
            });
        }

        /// <summary>
        /// 3. POST: /Grades/ToggleLock (Bật/Tắt khóa sổ điểm - Chỉ Leadership)
        /// </summary>
        [HttpPost]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleLock(int classId)
        {
            var cls = await _context.Classes.FindAsync(classId);
            if (cls == null) return Json(new { success = false, message = "Không tìm thấy lớp học." });

            cls.IsGradeLocked = !cls.IsGradeLocked;
            await _context.SaveChangesAsync();

            return Json(new
            {
                success = true,
                isLocked = cls.IsGradeLocked,
                message = cls.IsGradeLocked ? "Đã khóa sổ điểm thành công!" : "Đã mở khóa sổ điểm!"
            });
        }

        /// <summary>
        /// 4. POST: /Grades/AddCustomColumn (Thêm cột điểm cho lớp)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddCustomColumn([FromBody] CreateGradeColumnDto dto)
        {
            if (dto == null || !ModelState.IsValid || dto.ClassId <= 0 ||
                string.IsNullOrWhiteSpace(dto.DisplayName) ||
                dto.Semester is < 1 or > 2 ||
                dto.WeightFactor is < 1 or > 5)
            {
                return BadRequest(new { success = false, message = "Thông tin cột điểm không hợp lệ." });
            }

            var strategy = _context.Database.CreateExecutionStrategy();
            IActionResult? earlyResult = null;
            int invalidatedYearId = 0;
            string invalidatedGrade = string.Empty;
            int invalidatedClassId = 0;

            await strategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var transaction = await _context.Database.BeginTransactionAsync();

                var targetClass = await _context.Classes
                    .Include(c => c.AcademicYear)
                    .FirstOrDefaultAsync(c => c.Id == dto.ClassId);

                if (targetClass == null)
                {
                    earlyResult = BadRequest(new { success = false, message = "Lớp không tồn tại." });
                    return;
                }

                if (!await HasAccessToClassAsync(targetClass))
                {
                    earlyResult = StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền thao tác sổ điểm lớp này." });
                    return;
                }

                if (targetClass.AcademicYear == null || !targetClass.AcademicYear.IsCurrent)
                {
                    earlyResult = BadRequest(new { success = false, message = "Chỉ được thêm cột điểm cho lớp thuộc niên khóa hiện hành." });
                    return;
                }

                if (targetClass.IsGradeLocked)
                {
                    earlyResult = StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Sổ điểm đã khóa, không thể thêm cột." });
                    return;
                }

                var maxIndex = await _context.GradeConfigurations
                    .Where(g => g.AcademicYearId == targetClass.AcademicYearId &&
                                g.Semester == dto.Semester &&
                                (g.ClassRoomId == targetClass.Id || g.ClassRoomId == null))
                    .MaxAsync(g => (int?)g.ColumnIndex) ?? 0;

                var config = new GradeConfiguration
                {
                    AcademicYearId = targetClass.AcademicYearId,
                    GradeLevel = targetClass.GradeLevel,
                    ClassRoomId = targetClass.Id,
                    Semester = dto.Semester,
                    ScoreType = string.IsNullOrWhiteSpace(dto.ScoreType) ? "CUSTOM" : dto.ScoreType.Trim(),
                    DisplayName = dto.DisplayName.Trim(),
                    WeightFactor = dto.WeightFactor,
                    ColumnIndex = maxIndex + 1,
                    IsSacramentExam = false,
                    IsRequired = false,
                    CreatedAt = DateTime.UtcNow
                };

                _context.GradeConfigurations.Add(config);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                invalidatedYearId = targetClass.AcademicYearId;
                invalidatedGrade = targetClass.GradeLevel;
                invalidatedClassId = targetClass.Id;
            });

            if (earlyResult != null)
            {
                return earlyResult;
            }

            await _cacheService.InvalidateGradeConfigsCacheAsync(invalidatedYearId, invalidatedGrade, invalidatedClassId);
            return Json(new { success = true, message = "Thêm cột điểm thành công!" });
        }

        /// <summary>
        /// 5. POST: /Grades/DeleteCustomColumn (Xóa cột điểm riêng của lớp)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteCustomColumn(int columnId)
        {
            if (columnId <= 0)
            {
                return BadRequest(new { success = false, message = "Mã cột điểm không hợp lệ." });
            }

            var strategy = _context.Database.CreateExecutionStrategy();
            IActionResult? earlyResult = null;
            int invalidatedYearId = 0;
            string invalidatedGrade = string.Empty;
            int invalidatedClassId = 0;

            await strategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var transaction = await _context.Database.BeginTransactionAsync();

                var config = await _context.GradeConfigurations
                    .FirstOrDefaultAsync(c => c.Id == columnId);

                if (config == null || config.ClassRoomId == null)
                {
                    earlyResult = BadRequest(new { success = false, message = "Chỉ được xóa cột điểm tự tạo của riêng lớp." });
                    return;
                }

                if (string.Equals(config.ScoreType, GradeConfiguration.ScoreTypeAttendance, StringComparison.OrdinalIgnoreCase))
                {
                    earlyResult = BadRequest(new { success = false, message = "Không thể xóa cột điểm Chuyên cần bắt buộc của học kỳ." });
                    return;
                }

                var targetClass = await _context.Classes
                    .Include(c => c.AcademicYear)
                    .FirstOrDefaultAsync(c => c.Id == config.ClassRoomId.Value);

                if (targetClass == null)
                {
                    earlyResult = BadRequest(new { success = false, message = "Không tìm thấy lớp học của cột điểm." });
                    return;
                }

                if (!await HasAccessToClassAsync(targetClass))
                {
                    earlyResult = StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền thao tác sổ điểm lớp này." });
                    return;
                }

                if (targetClass.AcademicYear == null || !targetClass.AcademicYear.IsCurrent)
                {
                    earlyResult = BadRequest(new { success = false, message = "Chỉ được xóa cột điểm thuộc niên khóa hiện hành." });
                    return;
                }

                if (targetClass.IsGradeLocked)
                {
                    earlyResult = StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Sổ điểm đang khóa, không thể xóa cột điểm." });
                    return;
                }

                _context.GradeConfigurations.Remove(config);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                invalidatedYearId = targetClass.AcademicYearId;
                invalidatedGrade = targetClass.GradeLevel;
                invalidatedClassId = targetClass.Id;
            });

            if (earlyResult != null)
            {
                return earlyResult;
            }

            await _cacheService.InvalidateGradeConfigsCacheAsync(invalidatedYearId, invalidatedGrade, invalidatedClassId);
            return Json(new { success = true, message = "Đã xóa cột điểm." });
        }

        #region FEAT-P4-02: Smart Class Evaluation Endpoints (Xét Lên Lớp / Bí Tích / Tuyên Hứa)

        [HttpGet]
        public async Task<IActionResult> GetClassEvaluationSheet(int classId)
        {
            if (!await _classEvaluationService.CanUserEvaluateClassAsync(User, classId))
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền xem bảng xét duyệt lớp này." });

            var sheet = await _classEvaluationService.BuildEvaluationSheetAsync(classId);
            return Ok(new { success = true, data = sheet });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SubmitClassEvaluation([FromBody] SubmitClassEvaluationRequestDto dto)
        {
            if (dto == null || !ModelState.IsValid || dto.ClassId <= 0 || dto.Items == null)
                return BadRequest(new { success = false, message = "Dữ liệu xét duyệt không hợp lệ." });

            if (!await _classEvaluationService.CanUserEvaluateClassAsync(User, dto.ClassId))
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền thực hiện xét duyệt trên lớp này." });

            var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "Unknown";
            var (success, message, batchId) = await _classEvaluationService.SubmitClassEvaluationAsync(dto, User, ip);

            if (!success)
            {
                if (message.Contains("bị khóa", StringComparison.OrdinalIgnoreCase) ||
                    message.Contains("quyền", StringComparison.OrdinalIgnoreCase) ||
                    message.Contains("tự xét duyệt", StringComparison.OrdinalIgnoreCase))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message });
                }

                return BadRequest(new { success = false, message });
            }

            return Ok(new
            {
                success = true,
                message,
                batchId
            });
        }

        #endregion

        #region FEAT-P6-02: Xem xét, Gợi ý & Chốt Điểm Chuyên Cần (5 Bước + Redis Dry-run/Draft TTL 12h)

        /// <summary>
        /// GET: /Grades/AttendanceScoreReview?classId=...&semester=1
        /// Chỉ cho phép Admin (chế độ Dry-run) và GLV Chủ nhiệm (UserRole = Teacher + ClassTeachers.RoleInClass = 'HEAD').
        /// </summary>
        [HttpGet]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard},{UserRole.Teacher}")]
        public async Task<IActionResult> AttendanceScoreReview(int? classId, int semester = 1)
        {
            var (success, error, model) = await _attendanceReviewService.BuildPageViewModelAsync(User, classId, semester);
            if (!success || model == null)
            {
                return Forbid();
            }

            return View(model);
        }

        [HttpGet]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard},{UserRole.Teacher}")]
        public async Task<IActionResult> GetAttendanceReviewInit(int classId, int semester = 1, bool? dryRun = null)
        {
            var (success, statusCode, error, data) = await _attendanceReviewService.GetInitialStateAsync(User, classId, semester, dryRun);
            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message = error ?? "Không thể tải trạng thái chấm điểm chuyên cần." });
            }

            return Ok(new { success = true, data });
        }

        [HttpPost]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard},{UserRole.Teacher}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EnsureAttendanceScoreColumn([FromBody] EnsureAttendanceColumnRequestDto request)
        {
            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Thông tin thiết lập hệ số cột Chuyên cần không hợp lệ." });
            }

            var (success, statusCode, message, colId, weight, isAssumed) = await _attendanceReviewService.EnsureAttendanceColumnAsync(User, request);
            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message });
            }

            return Ok(new
            {
                success = true,
                message,
                data = new
                {
                    attendanceColumnId = colId,
                    weightFactor = weight,
                    isAssumedWeight = isAssumed
                }
            });
        }

        [HttpPost]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard},{UserRole.Teacher}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveAttendanceGradingConfig([FromBody] SaveTimeWindowAndFormulaRequestDto request)
        {
            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Dữ liệu khung thời gian và công thức không hợp lệ." });
            }

            var (success, statusCode, message, warnings) = await _attendanceReviewService.SaveTimeWindowAndFormulaAsync(User, request);
            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message, warnings });
            }

            return Ok(new { success = true, message, warnings });
        }

        [HttpGet]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard},{UserRole.Teacher}")]
        public async Task<IActionResult> GetAttendanceReviewStudents(
            int classId,
            int semester,
            DateTime fromDate,
            DateTime toDate,
            string? searchTerm = null,
            bool onlyMissing = true,
            bool isDryRun = false)
        {
            var (success, statusCode, error, data) = await _attendanceReviewService.GetStudentsWithStatsAsync(
                User, classId, semester, fromDate, toDate, searchTerm, onlyMissing, isDryRun);

            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message = error ?? "Không thể tải thống kê chuyên cần." });
            }

            return Ok(new { success = true, data });
        }

        [HttpPost]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard},{UserRole.Teacher}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveAttendanceReviewItemToRedis([FromBody] SaveReviewItemToRedisRequestDto request)
        {
            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Dữ liệu lưu điểm tạm không hợp lệ (Điểm phải từ 0.0 đến 10.0)." });
            }

            var (success, statusCode, message, savedItem) = await _attendanceReviewService.SaveSingleItemToQueueAsync(User, request);
            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message });
            }

            return Ok(new { success = true, message, data = savedItem });
        }

        [HttpPost]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard},{UserRole.Teacher}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BatchDryRunAttendanceScoresToRedis([FromBody] BatchDryRunToRedisRequestDto request)
        {
            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Dữ liệu tính nhanh toàn lớp không hợp lệ." });
            }

            var (success, statusCode, message, savedItems) = await _attendanceReviewService.BatchCalculateToQueueAsync(User, request);
            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message });
            }

            return Ok(new { success = true, message, data = savedItems });
        }

        [HttpPost]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard},{UserRole.Teacher}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveAttendanceReviewItemFromRedis([FromBody] RemoveReviewItemRequestDto request)
        {
            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Thông tin xóa không hợp lệ." });
            }

            var (success, statusCode, message) = await _attendanceReviewService.RemoveItemFromQueueAsync(User, request);
            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message });
            }

            return Ok(new { success = true, message });
        }

        [HttpPost]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard},{UserRole.Teacher}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EndAttendanceDryRun([FromBody] EndDryRunRequestDto request)
        {
            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Thông tin kết thúc Dry-run không hợp lệ." });
            }

            var (success, statusCode, message) = await _attendanceReviewService.EndDryRunAsync(User, request);
            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message });
            }

            return Ok(new { success = true, message });
        }

        [HttpPost]
        [Authorize(Roles = UserRole.Teacher)]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveAttendanceScoresToGradebook([FromBody] CommitAttendanceScoresRequestDto request)
        {
            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Yêu cầu chốt điểm vào Sổ điểm không hợp lệ." });
            }

            var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "Unknown";
            var (success, statusCode, message, committedCount) = await _attendanceReviewService.CommitQueueToGradebookAsync(User, request, ip);
            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message });
            }

            return Ok(new
            {
                success = true,
                message,
                data = new { committedCount }
            });
        }

        // --- FEAT-ATT-SAMPLE (TASK-ATT-09): Quản trị Mẫu chuẩn Giáo xứ (PDF) & Tùy chỉnh / Khôi phục lớp ---

        [HttpGet]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard},{UserRole.Teacher}")]
        public async Task<IActionResult> GetParishAttendanceSample(int semester = 1)
        {
            if (_attendanceFormulaConfigService == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new { success = false, message = "Dịch vụ cấu hình mẫu chưa được đăng ký." });
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return BadRequest(new { success = false, message = "Chưa có niên khóa hiện hành." });
            }

            var data = await _attendanceFormulaConfigService.GetParishSampleAsync(currentYear.Id, semester);
            return Ok(new { success = true, data });
        }

        [HttpPost]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.ExecutiveBoard}")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(20 * 1024 * 1024)]
        public async Task<IActionResult> SaveParishAttendanceSample([FromForm] SaveParishAttendanceSampleFormDto form, CancellationToken ct)
        {
            if (_attendanceFormulaConfigService == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new { success = false, message = "Dịch vụ cấu hình mẫu chưa được đăng ký." });
            }

            if (form == null || !ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Dữ liệu mẫu chuẩn không hợp lệ." });
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent, ct);
            if (currentYear == null)
            {
                return BadRequest(new { success = false, message = "Chưa có niên khóa hiện hành." });
            }

            AttendanceHybridFormulaDto? formula;
            try
            {
                formula = System.Text.Json.JsonSerializer.Deserialize<AttendanceHybridFormulaDto>(
                    form.FormulaJson,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch
            {
                return BadRequest(new { success = false, message = "Định dạng JSON công thức mẫu không hợp lệ." });
            }

            if (formula == null)
            {
                return BadRequest(new { success = false, message = "Công thức mẫu không được để trống." });
            }

            var (success, statusCode, message, data) = await _attendanceFormulaConfigService.SaveParishSampleAsync(
                User, currentYear.Id, form.Semester, formula, form.ReferencePdfFile, ct);

            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message });
            }

            return Ok(new { success = true, message, data });
        }

        [HttpPost]
        [Authorize(Roles = UserRole.Teacher)]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveClassCustomFormula([FromBody] SaveClassCustomFormulaRequestDto request)
        {
            if (_attendanceFormulaConfigService == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new { success = false, message = "Dịch vụ cấu hình mẫu chưa được đăng ký." });
            }

            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Dữ liệu công thức tùy chỉnh lớp không hợp lệ." });
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return BadRequest(new { success = false, message = "Chưa có niên khóa hiện hành." });
            }

            var (success, statusCode, message, source) = await _attendanceFormulaConfigService.SaveClassCustomAsync(
                User, currentYear.Id, request.Semester, request.ClassId, request.Formula);

            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message });
            }

            return Ok(new { success = true, message, data = new { formulaSource = source } });
        }

        [HttpPost]
        [Authorize(Roles = UserRole.Teacher)]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetClassFormulaToSample([FromBody] ResetClassFormulaRequestDto request)
        {
            if (_attendanceFormulaConfigService == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new { success = false, message = "Dịch vụ cấu hình mẫu chưa được đăng ký." });
            }

            if (request == null || !ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Yêu cầu khôi phục mẫu chuẩn không hợp lệ." });
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null)
            {
                return BadRequest(new { success = false, message = "Chưa có niên khóa hiện hành." });
            }

            var (success, statusCode, message, formula, source) = await _attendanceFormulaConfigService.ResetClassToParishSampleAsync(
                User, currentYear.Id, request.Semester, request.ClassId);

            if (!success)
            {
                return StatusCode(statusCode, new { success = false, message });
            }

            return Ok(new { success = true, message, data = new { formula, formulaSource = source } });
        }

        #endregion
    }
}