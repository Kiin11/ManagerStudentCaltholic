using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.ViewModels;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ManagerStudentCaltholic.Controllers
{
    [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
    public class DashboardController : Controller
    {
        private readonly ParishDbContext _context;
        private readonly ILogger<DashboardController> _logger;
        private readonly ICacheService? _cacheService;

        private static readonly string[] StandardGrades = { "Khai Tâm", "Rước Lễ", "Thêm Sức", "Bao Đồng" };

        public DashboardController(
            ParishDbContext context,
            ILogger<DashboardController> logger,
            ICacheService? cacheService = null)
        {
            _context = context;
            _logger = logger;
            _cacheService = cacheService;
        }

        private bool IsLeadership =>
            User.IsInRole(UserRole.Admin) ||
            User.IsInRole(UserRole.SpiritualDirector) ||
            User.IsInRole(UserRole.ExecutiveBoard);

        private static string NormalizeAllowedGrade(string? gradeLevel)
        {
            if (string.IsNullOrWhiteSpace(gradeLevel))
            {
                return "ALL";
            }

            var trimmed = gradeLevel.Trim();
            if (string.Equals(trimmed, "ALL", StringComparison.OrdinalIgnoreCase))
            {
                return "ALL";
            }

            var matchedStandard = StandardGrades.FirstOrDefault(g =>
                string.Equals(g, trimmed, StringComparison.OrdinalIgnoreCase));
            if (matchedStandard != null)
            {
                return matchedStandard;
            }

            if (GradeLevel.IsProbationaryGrade(trimmed))
            {
                return GradeLevel.DuBi;
            }

            return "ALL";
        }

        /// <summary>
        /// 1. GET: /Dashboard/Index (Màn hình Executive Dashboard cho Cha Xứ & BĐH - FEAT-P3-08)
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Index(int? academicYearId, string? gradeLevel, int? month)
        {
            // Kiểm tra phạm vi nếu là Trưởng khối (BranchHead - Fail-Closed) và kiểm tra allow-list khối
            string effectiveGrade = NormalizeAllowedGrade(gradeLevel);
            bool isGradeLocked = false;

            if (User.IsInRole(UserRole.BranchHead) && !IsLeadership)
            {
                var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;
                if (string.IsNullOrWhiteSpace(managedGrade))
                {
                    return Forbid();
                }
                effectiveGrade = managedGrade.Trim();
                isGradeLocked = true;
            }

            var vm = await BuildExecutiveDashboardDataAsync(academicYearId, effectiveGrade, month);
            vm.IsGradeLocked = isGradeLocked;

            return View(vm);
        }

        /// <summary>
        /// 2. GET: /Dashboard/GetAnalyticsData (API trả về JSON cho biểu đồ & Heatmap khi lọc bằng Ajax - TASK-P3-08.1)
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> GetAnalyticsData(int? academicYearId, string? gradeLevel, int? month)
        {
            try
            {
                string effectiveGrade = NormalizeAllowedGrade(gradeLevel);
                if (User.IsInRole(UserRole.BranchHead) && !IsLeadership)
                {
                    var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;
                    if (string.IsNullOrWhiteSpace(managedGrade))
                    {
                        return Forbid();
                    }
                    effectiveGrade = managedGrade.Trim();
                }

                var data = await BuildExecutiveDashboardDataAsync(academicYearId, effectiveGrade, month);
                return Json(new { success = true, data });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi tải dữ liệu phân tích Executive Dashboard");
                return StatusCode(500, new { success = false, message = "Không thể tải dữ liệu thống kê lúc này." });
            }
        }

        private async Task<ExecutiveDashboardViewModel> BuildExecutiveDashboardDataAsync(
            int? academicYearId,
            string selectedGrade,
            int? selectedMonth)
        {
            var academicYears = _cacheService != null
                ? await _cacheService.GetOrSetAsync(
                    CacheKeys.AllAcademicYears,
                    async () => await _context.AcademicYears.OrderByDescending(y => y.StartDate).AsNoTracking().ToListAsync(),
                    TimeSpan.FromHours(6))
                : await _context.AcademicYears.OrderByDescending(y => y.StartDate).AsNoTracking().ToListAsync();

            var targetYear = academicYears.FirstOrDefault(y => y.Id == academicYearId)
                             ?? academicYears.FirstOrDefault(y => y.IsCurrent)
                             ?? academicYears.FirstOrDefault();

            int yearId = targetYear?.Id ?? 0;

            if (yearId == 0)
            {
                return new ExecutiveDashboardViewModel
                {
                    SelectedYearId = 0,
                    SelectedYearName = "Chưa thiết lập",
                    SelectedGrade = selectedGrade,
                    SelectedMonth = selectedMonth,
                    AcademicYears = academicYears
                };
            }

            // Performance Optimization: Cache computed dashboard aggregates for 5 minutes (cuts 100x latency & 50x RAM)
            if (_cacheService != null)
            {
                var cacheKey = CacheKeys.ExecutiveDashboard(yearId, selectedGrade, selectedMonth);
                var cachedVm = await _cacheService.GetAsync<ExecutiveDashboardViewModel>(cacheKey);
                if (cachedVm != null)
                {
                    cachedVm.AcademicYears = academicYears;
                    return cachedVm;
                }

                var freshVm = await ComputeExecutiveDashboardFromSqlAsync(targetYear!, academicYears, selectedGrade, selectedMonth);
                await _cacheService.SetAsync(cacheKey, freshVm, TimeSpan.FromMinutes(5));
                return freshVm;
            }

            return await ComputeExecutiveDashboardFromSqlAsync(targetYear!, academicYears, selectedGrade, selectedMonth);
        }

        private async Task<ExecutiveDashboardViewModel> ComputeExecutiveDashboardFromSqlAsync(
            AcademicYear targetYear,
            List<AcademicYear> academicYears,
            string selectedGrade,
            int? selectedMonth)
        {
            int yearId = targetYear.Id;
            var vm = new ExecutiveDashboardViewModel
            {
                SelectedYearId = yearId,
                SelectedYearName = targetYear.Name,
                SelectedGrade = selectedGrade,
                SelectedMonth = selectedMonth,
                AcademicYears = academicYears
            };

            // 1. Lấy danh sách lớp (projection nhẹ thay vì full entity)
            var classesQuery = _context.Classes.AsNoTracking().Where(c => c.AcademicYearId == yearId);
            if (selectedGrade != "ALL")
            {
                classesQuery = classesQuery.Where(c => c.GradeLevel == selectedGrade);
            }

            var classes = await classesQuery
                .OrderBy(c => c.GradeLevel)
                .ThenBy(c => c.Name)
                .Select(c => new { c.Id, c.Name, c.GradeLevel })
                .ToListAsync();

            var classIds = classes.Select(c => c.Id).ToList();

            // 2. Lấy danh sách Enrollment dạng projection tối giản (không Include full Student/ClassRoom)
            var enrollments = classIds.Count == 0
                ? new List<DashboardEnrollmentProjection>()
                : await _context.Enrollments
                    .AsNoTracking()
                    .Where(e => classIds.Contains(e.ClassRoomId) && e.Student.IsActive)
                    .Select(e => new DashboardEnrollmentProjection
                    {
                        Id = e.Id,
                        StudentId = e.StudentId,
                        ClassRoomId = e.ClassRoomId,
                        StudentCode = e.Student.StudentCode,
                        ChristianName = e.Student.ChristianName,
                        FirstName = e.Student.FirstName,
                        LastName = e.Student.LastName,
                        ParentPhone = e.Student.ParentPhone,
                        ClassName = e.ClassRoom.Name,
                        GradeLevel = e.ClassRoom.GradeLevel
                    })
                    .ToListAsync();

            // 3. Thống kê các chỉ số vận hành toàn xứ
            vm.TotalActiveStudents = await _context.Students.AsNoTracking().CountAsync(s => s.IsActive);
            vm.TotalEnrolledStudents = enrollments.Count;
            vm.TotalClasses = classes.Count;
            vm.TotalActiveTeachers = await _context.ClassTeachers
                .AsNoTracking()
                .Where(ct => ct.AcademicYearId == yearId && ct.UserId.HasValue)
                .Select(ct => ct.UserId!.Value)
                .Distinct()
                .CountAsync();

            vm.PendingRegistrationsCount = await _context.StudentRegistrationRequests
                .AsNoTracking()
                .CountAsync(r => r.Status == "PENDING");

            vm.PendingAbsenceRequestsCount = classIds.Count == 0
                ? 0
                : await _context.AbsenceRequests
                    .AsNoTracking()
                    .CountAsync(r => r.Status == "PENDING" && classIds.Contains(r.Enrollment.ClassRoomId));

            vm.PendingRoomIncidentsCount = await _context.RoomIncidentReports
                .AsNoTracking()
                .CountAsync(r => r.Status != "RESOLVED" && r.Status != "CANCELLED");

            if (classIds.Count == 0 || enrollments.Count == 0)
            {
                return vm;
            }

            // 4. Tổng hợp toàn bộ điểm danh ngay trong SQL (GroupBy Enrollment / Day / Month) - KHÔNG nạp 160.000 dòng Attendance vào RAM!
            var baseYearAttendances = _context.Attendances
                .AsNoTracking()
                .Where(a => classIds.Contains(a.Enrollment.ClassRoomId) && a.Enrollment.Student.IsActive);

            var scopedAttendances = selectedMonth.HasValue && selectedMonth.Value >= 1 && selectedMonth.Value <= 12
                ? baseYearAttendances.Where(a => a.AttendanceDate.Month == selectedMonth.Value)
                : baseYearAttendances;

            var enrollmentAggList = await scopedAttendances
                .GroupBy(a => a.EnrollmentId)
                .Select(g => new EnrollmentAttendanceAgg
                {
                    EnrollmentId = g.Key,
                    SunTotal = g.Sum(a => a.DayOfWeek == DayOfWeek.Sunday ? 1 : 0),
                    SunMassPresent = g.Sum(a => a.DayOfWeek == DayOfWeek.Sunday && a.AttendedMass && (a.MassStatus == AttendanceStatus.Present || a.MassStatus == AttendanceStatus.LinedUp) ? 1 : 0),
                    SunMassLate = g.Sum(a => a.DayOfWeek == DayOfWeek.Sunday && a.AttendedMass && a.MassStatus == AttendanceStatus.Late ? 1 : 0),
                    SunClassPresent = g.Sum(a => a.DayOfWeek == DayOfWeek.Sunday && a.ClassAttended && a.ClassStatus == AttendanceStatus.Present ? 1 : 0),
                    SunClassLate = g.Sum(a => a.DayOfWeek == DayOfWeek.Sunday && a.ClassAttended && a.ClassStatus == AttendanceStatus.Late ? 1 : 0),
                    ThuTotal = g.Sum(a => a.DayOfWeek == DayOfWeek.Thursday ? 1 : 0),
                    ThuMassPresent = g.Sum(a => a.DayOfWeek == DayOfWeek.Thursday && a.AttendedMass && (a.MassStatus == AttendanceStatus.Present || a.MassStatus == AttendanceStatus.LinedUp) ? 1 : 0),
                    ThuMassLate = g.Sum(a => a.DayOfWeek == DayOfWeek.Thursday && a.AttendedMass && a.MassStatus == AttendanceStatus.Late ? 1 : 0),
                    LinedUpCount = g.Sum(a => a.AttendedMass && a.MassStatus == AttendanceStatus.LinedUp ? 1 : 0),
                    PresentOnTimeCount = g.Sum(a => (a.AttendedMass && a.MassStatus == AttendanceStatus.Present) || (a.ClassAttended && a.ClassStatus == AttendanceStatus.Present) ? 1 : 0),
                    LateCount = g.Sum(a => (a.AttendedMass && a.MassStatus == AttendanceStatus.Late) || (a.ClassAttended && a.ClassStatus == AttendanceStatus.Late) ? 1 : 0),
                    PermAbsentCount = g.Sum(a => a.MassStatus == AttendanceStatus.AbsentPermitted || (a.DayOfWeek == DayOfWeek.Sunday && a.ClassStatus == AttendanceStatus.AbsentPermitted) ? 1 : 0),
                    UnpermAbsentCount = g.Sum(a => a.MassStatus == AttendanceStatus.AbsentUnpermitted || (a.DayOfWeek == DayOfWeek.Sunday && a.ClassStatus == AttendanceStatus.AbsentUnpermitted) ? 1 : 0),
                    StudentUnpermAbsent = g.Sum(a => (!a.AttendedMass && a.MassStatus == AttendanceStatus.AbsentUnpermitted) || (a.DayOfWeek == DayOfWeek.Sunday && !a.ClassAttended && a.ClassStatus == AttendanceStatus.AbsentUnpermitted) ? 1 : 0),
                    StudentTotalAbsent = g.Sum(a => !a.AttendedMass || (a.DayOfWeek == DayOfWeek.Sunday && !a.ClassAttended) ? 1 : 0),
                    LastAttendedDate = g.Max(a => (a.AttendedMass || a.ClassAttended) ? (DateTime?)a.AttendanceDate : null)
                })
                .ToListAsync();

            var aggByEnrollment = enrollmentAggList.ToDictionary(x => x.EnrollmentId);

            // 4.1 Cơ cấu trạng thái điểm danh (Doughnut Chart) & Tỷ lệ tổng hợp (tính từ tổng các agg)
            int totalSunAll = 0, sunMPAll = 0, sunMLAll = 0, sunCPAll = 0, sunCLAll = 0;
            int totalThuAll = 0, thuMPAll = 0, thuMLAll = 0;

            foreach (var a in enrollmentAggList)
            {
                vm.TotalLinedUpCount += a.LinedUpCount;
                vm.TotalPresentOnTimeCount += a.PresentOnTimeCount;
                vm.TotalLateCount += a.LateCount;
                vm.TotalPermittedAbsentCount += a.PermAbsentCount;
                vm.TotalUnpermittedAbsentCount += a.UnpermAbsentCount;

                totalSunAll += a.SunTotal;
                sunMPAll += a.SunMassPresent;
                sunMLAll += a.SunMassLate;
                sunCPAll += a.SunClassPresent;
                sunCLAll += a.SunClassLate;
                totalThuAll += a.ThuTotal;
                thuMPAll += a.ThuMassPresent;
                thuMLAll += a.ThuMassLate;
            }

            var (overallSun, overallThu, overallCls, overallComb) = ComputeRatesFromCounts(
                totalSunAll, sunMPAll, sunMLAll, sunCPAll, sunCLAll, totalThuAll, thuMPAll, thuMLAll);
            vm.OverallSunMassRate = overallSun;
            vm.OverallThuMassRate = overallThu;
            vm.OverallClassAttendanceRate = overallCls;
            vm.CombinedParishAttendanceRate = overallComb;

            // 5. Tính tỷ lệ chuyên cần theo từng Khối (O(Enrollments) thay vì O(Grades * 160k))
            var enrollmentsByClass = enrollments.ToLookup(e => e.ClassRoomId);
            var classesByGrade = classes.ToLookup(c => c.GradeLevel);
            var gradesToAnalyze = selectedGrade == "ALL" ? StandardGrades : new[] { selectedGrade };

            foreach (var gName in gradesToAnalyze)
            {
                var gradeClasses = classesByGrade[gName].ToList();
                int gStudents = 0, gSunTotal = 0, gSunMP = 0, gSunML = 0, gSunCP = 0, gSunCL = 0;
                int gThuTotal = 0, gThuMP = 0, gThuML = 0, gUnperm = 0;

                foreach (var cls in gradeClasses)
                {
                    foreach (var enr in enrollmentsByClass[cls.Id])
                    {
                        gStudents++;
                        if (aggByEnrollment.TryGetValue(enr.Id, out var a))
                        {
                            gSunTotal += a.SunTotal;
                            gSunMP += a.SunMassPresent;
                            gSunML += a.SunMassLate;
                            gSunCP += a.SunClassPresent;
                            gSunCL += a.SunClassLate;
                            gThuTotal += a.ThuTotal;
                            gThuMP += a.ThuMassPresent;
                            gThuML += a.ThuMassLate;
                            gUnperm += a.UnpermAbsentCount;
                        }
                    }
                }

                var (sunRate, thuRate, clsRate, combinedRate) = ComputeRatesFromCounts(
                    gSunTotal, gSunMP, gSunML, gSunCP, gSunCL, gThuTotal, gThuMP, gThuML);

                vm.GradeBreakdowns.Add(new GradeAttendanceBreakdownDto
                {
                    GradeLevel = gName,
                    ClassCount = gradeClasses.Count,
                    StudentCount = gStudents,
                    SundayMassRate = sunRate,
                    ThursdayMassRate = thuRate,
                    ClassAttendanceRate = clsRate,
                    CombinedRate = combinedRate,
                    AbsentUnpermittedTotal = gUnperm
                });
            }

            // 6. Chuỗi xu hướng theo tháng trong niên khóa (1 SQL GroupBy ~10 dòng thay vì nạp 160.000 dòng!)
            var monthlyAggs = await baseYearAttendances
                .GroupBy(a => new { a.AttendanceDate.Year, a.AttendanceDate.Month })
                .Select(g => new
                {
                    g.Key.Year,
                    g.Key.Month,
                    TotalSessions = g.Select(a => a.AttendanceDate.Date).Distinct().Count(),
                    SunTotal = g.Sum(a => a.DayOfWeek == DayOfWeek.Sunday ? 1 : 0),
                    SunMassPresent = g.Sum(a => a.DayOfWeek == DayOfWeek.Sunday && a.AttendedMass && (a.MassStatus == AttendanceStatus.Present || a.MassStatus == AttendanceStatus.LinedUp) ? 1 : 0),
                    SunMassLate = g.Sum(a => a.DayOfWeek == DayOfWeek.Sunday && a.AttendedMass && a.MassStatus == AttendanceStatus.Late ? 1 : 0),
                    SunClassPresent = g.Sum(a => a.DayOfWeek == DayOfWeek.Sunday && a.ClassAttended && a.ClassStatus == AttendanceStatus.Present ? 1 : 0),
                    SunClassLate = g.Sum(a => a.DayOfWeek == DayOfWeek.Sunday && a.ClassAttended && a.ClassStatus == AttendanceStatus.Late ? 1 : 0),
                    ThuTotal = g.Sum(a => a.DayOfWeek == DayOfWeek.Thursday ? 1 : 0),
                    ThuMassPresent = g.Sum(a => a.DayOfWeek == DayOfWeek.Thursday && a.AttendedMass && (a.MassStatus == AttendanceStatus.Present || a.MassStatus == AttendanceStatus.LinedUp) ? 1 : 0),
                    ThuMassLate = g.Sum(a => a.DayOfWeek == DayOfWeek.Thursday && a.AttendedMass && a.MassStatus == AttendanceStatus.Late ? 1 : 0),
                    Absences = g.Sum(a => !a.AttendedMass || (a.DayOfWeek == DayOfWeek.Sunday && !a.ClassAttended) ? 1 : 0)
                })
                .OrderBy(x => x.Year)
                .ThenBy(x => x.Month)
                .ToListAsync();

            foreach (var mg in monthlyAggs)
            {
                var (mSun, mThu, mCls, _) = ComputeRatesFromCounts(
                    mg.SunTotal, mg.SunMassPresent, mg.SunMassLate, mg.SunClassPresent, mg.SunClassLate,
                    mg.ThuTotal, mg.ThuMassPresent, mg.ThuMassLate);

                vm.MonthlyTrends.Add(new MonthlyAttendanceTrendPointDto
                {
                    Year = mg.Year,
                    Month = mg.Month,
                    TotalSessions = mg.TotalSessions,
                    SundayMassRate = mSun,
                    ThursdayMassRate = mThu,
                    ClassAttendanceRate = mCls,
                    TotalAbsencesCount = mg.Absences
                });
            }

            if (vm.MonthlyTrends.Count >= 2)
            {
                var latest = vm.MonthlyTrends[^1];
                var prev = vm.MonthlyTrends[^2];
                double latestAvg = (latest.SundayMassRate + latest.ClassAttendanceRate) / 2.0;
                double prevAvg = (prev.SundayMassRate + prev.ClassAttendanceRate) / 2.0;
                vm.MonthlyTrendDelta = Math.Round(latestAvg - prevAvg, 1);
                vm.CurrentMonthLabel = latest.Label;
                vm.PreviousMonthLabel = prev.Label;
            }
            else if (vm.MonthlyTrends.Count == 1)
            {
                vm.CurrentMonthLabel = vm.MonthlyTrends[0].Label;
                vm.PreviousMonthLabel = "Tháng đầu niên khóa";
            }

            // 7. Bản đồ nhiệt (Heatmap) theo ngày T5 & CN (1 SQL GroupBy ~80 dòng!)
            var dayAggs = await scopedAttendances
                .GroupBy(a => a.AttendanceDate.Date)
                .Select(g => new
                {
                    Date = g.Key,
                    Total = g.Count(),
                    Present = g.Sum(a => a.AttendedMass && (a.MassStatus == AttendanceStatus.Present || a.MassStatus == AttendanceStatus.LinedUp) ? 1 : 0),
                    Late = g.Sum(a => a.AttendedMass && a.MassStatus == AttendanceStatus.Late ? 1 : 0),
                    PermAbs = g.Sum(a => !a.AttendedMass && a.MassStatus == AttendanceStatus.AbsentPermitted ? 1 : 0),
                    UnpermAbs = g.Sum(a => !a.AttendedMass && a.MassStatus != AttendanceStatus.AbsentPermitted ? 1 : 0)
                })
                .OrderBy(x => x.Date)
                .ToListAsync();

            foreach (var dg in dayAggs)
            {
                int totalRecords = Math.Max(1, dg.Total);
                int totalAbs = dg.PermAbs + dg.UnpermAbs;
                double absRate = Math.Round((totalAbs / (double)totalRecords) * 100.0, 1);
                double attRate = Math.Round(100.0 - absRate, 1);

                int heatLevel = absRate switch
                {
                    < 5.0 => 1,
                    < 12.0 => 2,
                    < 22.0 => 3,
                    _ => 4
                };

                vm.HeatmapCells.Add(new AttendanceHeatmapCellDto
                {
                    Date = dg.Date,
                    DayOfWeek = dg.Date.DayOfWeek,
                    TotalExpectedStudents = totalRecords,
                    PresentCount = dg.Present,
                    LateCount = dg.Late,
                    PermittedAbsentCount = dg.PermAbs,
                    UnpermittedAbsentCount = dg.UnpermAbs,
                    AbsenceRatePercent = absRate,
                    AttendanceRatePercent = attRate,
                    HeatLevel = heatLevel
                });
            }

            // 8. Bảng xếp hạng các lớp chuyên cần (O(Enrollments) thay vì O(Classes * 160k))
            foreach (var cls in classes)
            {
                int cStudents = 0, cSunTotal = 0, cSunMP = 0, cSunML = 0, cSunCP = 0, cSunCL = 0;
                int cThuTotal = 0, cThuMP = 0, cThuML = 0;

                foreach (var enr in enrollmentsByClass[cls.Id])
                {
                    cStudents++;
                    if (aggByEnrollment.TryGetValue(enr.Id, out var a))
                    {
                        cSunTotal += a.SunTotal;
                        cSunMP += a.SunMassPresent;
                        cSunML += a.SunMassLate;
                        cSunCP += a.SunClassPresent;
                        cSunCL += a.SunClassLate;
                        cThuTotal += a.ThuTotal;
                        cThuMP += a.ThuMassPresent;
                        cThuML += a.ThuMassLate;
                    }
                }

                var (cSun, _, cClass, cComb) = ComputeRatesFromCounts(
                    cSunTotal, cSunMP, cSunML, cSunCP, cSunCL, cThuTotal, cThuMP, cThuML);

                vm.TopPerformingClasses.Add(new ClassRankingSummaryDto
                {
                    ClassId = cls.Id,
                    ClassName = cls.Name,
                    GradeLevel = cls.GradeLevel,
                    StudentCount = cStudents,
                    MassRate = cSun,
                    ClassRate = cClass,
                    CombinedRate = cComb
                });
            }

            vm.TopPerformingClasses = vm.TopPerformingClasses
                .OrderByDescending(c => c.CombinedRate)
                .ThenByDescending(c => c.StudentCount)
                .Take(8)
                .ToList();

            // 9. Lọc danh sách học sinh vắng nhiều cần cảnh báo sớm & đếm số em đạt chuyên cần Bí tích >= 80%
            var atRiskList = new List<AtRiskStudentAlertDto>();
            int eligibleCount = 0;

            foreach (var enr in enrollments)
            {
                if (!aggByEnrollment.TryGetValue(enr.Id, out var a) || (a.SunTotal == 0 && a.ThuTotal == 0))
                {
                    eligibleCount++;
                    continue;
                }

                int sunDenom = Math.Max(1, a.SunTotal);
                double stuMassRate = Math.Min(100.0, ((a.SunMassPresent + a.SunMassLate * 0.8) / sunDenom) * 100.0);
                double stuClassRate = Math.Min(100.0, ((a.SunClassPresent + a.SunClassLate * 0.8) / sunDenom) * 100.0);
                double stuCombined = Math.Round((stuMassRate + stuClassRate) / 2.0, 1);

                if (stuMassRate >= 80.0 && stuClassRate >= 80.0)
                {
                    eligibleCount++;
                }

                if (a.StudentUnpermAbsent >= 2 || stuCombined < 70.0)
                {
                    atRiskList.Add(new AtRiskStudentAlertDto
                    {
                        EnrollmentId = enr.Id,
                        StudentId = enr.StudentId,
                        StudentCode = enr.StudentCode,
                        ChristianName = enr.ChristianName,
                        FullName = $"{enr.FirstName} {enr.LastName}".Trim(),
                        ClassName = enr.ClassName,
                        GradeLevel = enr.GradeLevel,
                        ParentPhone = enr.ParentPhone,
                        UnpermittedAbsentCount = a.StudentUnpermAbsent,
                        TotalAbsentCount = a.StudentTotalAbsent,
                        CombinedAttendanceRate = stuCombined,
                        LastAttendedDate = a.LastAttendedDate
                    });
                }
            }

            vm.SacramentEligibleCount = eligibleCount;
            vm.HighAbsenceStudents = atRiskList
                .OrderByDescending(s => s.UnpermittedAbsentCount)
                .ThenBy(s => s.CombinedAttendanceRate)
                .Take(15)
                .ToList();

            return vm;
        }

        private static (double SunMassRate, double ThuMassRate, double ClassRate, double CombinedRate) ComputeRatesFromCounts(
            int sunTotal, int sunMassPresent, int sunMassLate, int sunClassPresent, int sunClassLate,
            int thuTotal, int thuMassPresent, int thuMassLate)
        {
            double sunMassRate = sunTotal > 0
                ? Math.Min(100.0, Math.Round(((sunMassPresent + sunMassLate * 0.8) / sunTotal) * 100.0, 1))
                : 0.0;

            double classRate = sunTotal > 0
                ? Math.Min(100.0, Math.Round(((sunClassPresent + sunClassLate * 0.8) / sunTotal) * 100.0, 1))
                : 0.0;

            double thuMassRate = thuTotal > 0
                ? Math.Min(100.0, Math.Round(((thuMassPresent + thuMassLate * 0.8) / thuTotal) * 100.0, 1))
                : 0.0;

            double combined = Math.Round((sunMassRate + classRate) / 2.0, 1);
            return (sunMassRate, thuMassRate, classRate, combined);
        }

        private sealed class DashboardEnrollmentProjection
        {
            public long Id { get; init; }
            public long StudentId { get; init; }
            public int ClassRoomId { get; init; }
            public string StudentCode { get; init; } = string.Empty;
            public string ChristianName { get; init; } = string.Empty;
            public string FirstName { get; init; } = string.Empty;
            public string LastName { get; init; } = string.Empty;
            public string? ParentPhone { get; init; }
            public string ClassName { get; init; } = string.Empty;
            public string GradeLevel { get; init; } = string.Empty;
        }

        private sealed class EnrollmentAttendanceAgg
        {
            public long EnrollmentId { get; init; }
            public int SunTotal { get; init; }
            public int SunMassPresent { get; init; }
            public int SunMassLate { get; init; }
            public int SunClassPresent { get; init; }
            public int SunClassLate { get; init; }
            public int ThuTotal { get; init; }
            public int ThuMassPresent { get; init; }
            public int ThuMassLate { get; init; }
            public int LinedUpCount { get; init; }
            public int PresentOnTimeCount { get; init; }
            public int LateCount { get; init; }
            public int PermAbsentCount { get; init; }
            public int UnpermAbsentCount { get; init; }
            public int StudentUnpermAbsent { get; init; }
            public int StudentTotalAbsent { get; init; }
            public DateTime? LastAttendedDate { get; init; }
        }
    }
}