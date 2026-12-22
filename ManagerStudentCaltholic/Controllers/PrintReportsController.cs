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
    [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead},{UserRole.Teacher}")]
    public class PrintReportsController : Controller
    {
        private readonly ParishDbContext _context;
        private readonly IGradeCalculationService _gradeService;

        public PrintReportsController(ParishDbContext context, IGradeCalculationService gradeService)
        {
            _context = context;
            _gradeService = gradeService;
        }

        // =========================================================================
        // Trang chọn lớp & in hàng loạt Phiếu điểm, Giấy khen, Chứng chỉ Bí tích
        // =========================================================================
        [HttpGet]
        public async Task<IActionResult> Index(int? classId = null)
        {
            var currentYear = await _context.AcademicYears
                .AsNoTracking()
                .FirstOrDefaultAsync(y => y.IsCurrent);

            var vm = new PrintReportsIndexViewModel
            {
                CurrentAcademicYearName = currentYear?.Name ?? "Chưa thiết lập"
            };

            if (currentYear == null)
            {
                return View(vm);
            }

            var query = _context.Classes
                .AsNoTracking()
                .Where(c => c.AcademicYearId == currentYear.Id);

            bool isFullAccess = User.IsInRole(UserRole.Admin) ||
                                User.IsInRole(UserRole.SpiritualDirector) ||
                                User.IsInRole(UserRole.ExecutiveBoard);

            if (!isFullAccess)
            {
                if (User.IsInRole(UserRole.BranchHead))
                {
                    var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;
                    if (!string.IsNullOrWhiteSpace(managedGrade))
                    {
                        query = query.Where(c => c.GradeLevel == managedGrade);
                    }
                    else
                    {
                        return View(vm);
                    }
                }
                else
                {
                    var userIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                    if (!long.TryParse(userIdStr, out var uid))
                    {
                        return View(vm);
                    }

                    var assignedIds = await _context.ClassTeachers
                        .AsNoTracking()
                        .Where(ct => ct.UserId == uid)
                        .Select(ct => ct.ClassRoomId)
                        .ToListAsync();

                    query = query.Where(c => assignedIds.Contains(c.Id));
                }
            }

            var rawClasses = await query
                .OrderBy(c => c.GradeLevel)
                .ThenBy(c => c.Name)
                .Select(c => new
                {
                    c.Id,
                    c.Name,
                    c.GradeLevel,
                    StudentCount = c.Enrollments.Count(e => e.Student.IsActive)
                })
                .ToListAsync();

            vm.Classes = rawClasses
                .Select(c => new PrintClassOptionDto
                {
                    Id = c.Id,
                    Name = c.Name,
                    GradeLevel = c.GradeLevel,
                    StudentCount = c.StudentCount,
                    IsSacramentClass = IsSacramentClass(c.Name, c.GradeLevel)
                })
                .ToList();

            if (vm.Classes.Any())
            {
                vm.SelectedClassId = classId.HasValue && vm.Classes.Any(c => c.Id == classId.Value)
                    ? classId.Value
                    : vm.Classes.First().Id;
            }

            return View(vm);
        }

        // =========================================================================
        // In Phiếu Liên Lạc Gia Đình (Khổ A5)
        // =========================================================================
        [HttpGet]
        public async Task<IActionResult> ReportCards(int classId)
        {
            var targetClass = await _context.Classes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == classId);
            if (targetClass == null) return NotFound();
            if (!await HasAccessToClassAsync(targetClass)) return Forbid();

            var model = await BuildBatchPrintData(classId);
            if (model == null) return NotFound();
            return View(model);
        }

        // =========================================================================
        // In Chứng Chỉ Hoàn Tất Bí Tích (Khổ A4 Ngang - RL2, TS3, BD3)
        // =========================================================================
        [HttpGet]
        public async Task<IActionResult> SacramentCertificates(int classId)
        {
            var targetClass = await _context.Classes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == classId);
            if (targetClass == null) return NotFound();
            if (!await HasAccessToClassAsync(targetClass)) return Forbid();

            var model = await BuildBatchPrintData(classId);
            if (model == null) return NotFound();
            // Lọc các em đủ điều kiện
            model.Students = model.Students.Where(s => s.IsEligibleForSacrament).ToList();
            return View(model);
        }

        // =========================================================================
        // In Giấy Khen Học Lực Cuối Năm (Khổ A4 Ngang - Loại Khá, Giỏi, Xuất sắc)
        // =========================================================================
        [HttpGet]
        public async Task<IActionResult> CertificatesOfMerit(int classId)
        {
            var targetClass = await _context.Classes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == classId);
            if (targetClass == null) return NotFound();
            if (!await HasAccessToClassAsync(targetClass)) return Forbid();

            var model = await BuildBatchPrintData(classId);
            if (model == null) return NotFound();
            // Lọc các em đạt danh hiệu Khá trở lên
            model.Students = model.Students
                .Where(s => s.AcademicRank == "Xuất sắc" || s.AcademicRank == "Giỏi" || s.AcademicRank == "Khá")
                .ToList();
            return View(model);
        }

        private async Task<BatchPrintViewModel?> BuildBatchPrintData(int classId)
        {
            var targetClass = await _context.Classes
                .Include(c => c.AcademicYear)
                .Include(c => c.Enrollments)
                    .ThenInclude(e => e.Student)
                .Include(c => c.Enrollments)
                    .ThenInclude(e => e.GradeRecords)
                .AsSplitQuery()
                .FirstOrDefaultAsync(c => c.Id == classId);

            if (targetClass == null) return null;

            // P2-LOG-14 FIX 1: Lọc đúng cột điểm chung (ClassRoomId == null) hoặc cột điểm riêng của đúng lớp này
            var configs = await _context.GradeConfigurations
                .Where(g => g.AcademicYearId == targetClass.AcademicYearId &&
                            (g.GradeLevel == "ALL" || g.GradeLevel == targetClass.GradeLevel) &&
                            (g.ClassRoomId == null || g.ClassRoomId == targetClass.Id))
                .AsNoTracking()
                .ToListAsync();

            var enrollmentIds = targetClass.Enrollments.Select(e => e.Id).ToList();
            var attendances = await _context.Attendances
                .Where(a => enrollmentIds.Contains(a.EnrollmentId))
                .AsNoTracking()
                .ToListAsync();

            // P2-LOG-14 FIX 2: Tính chuyên cần kết hợp cả Lễ Chúa Nhật và Giờ Học Giáo Lý
            var totalSunMassSessions = Math.Max(1, attendances
                .Where(a => a.DayOfWeek == DayOfWeek.Sunday && (a.AttendedMass || a.MassStatus != AttendanceStatus.AbsentUnpermitted))
                .Select(a => a.AttendanceDate.Date).Distinct().Count());

            var totalClassSessions = Math.Max(1, attendances
                .Where(a => a.ClassAttended || a.ClassStatus != AttendanceStatus.AbsentUnpermitted)
                .Select(a => a.AttendanceDate.Date).Distinct().Count());

            var hk1Configs = configs.Where(c => c.Semester == 1).ToList();
            var hk2Configs = configs.Where(c => c.Semester == 2).ToList();

            var studentItems = targetClass.Enrollments
                .Where(e => e.Student.IsActive)
                .OrderBy(e => e.Student.StudentCode).ThenBy(e => e.Student.LastName)
                .Select(e =>
                {
                    var attList = attendances.Where(a => a.EnrollmentId == e.Id).ToList();

                    var massPresent = attList.Count(a => a.DayOfWeek == DayOfWeek.Sunday && a.AttendedMass && (a.MassStatus == AttendanceStatus.Present || a.MassStatus == AttendanceStatus.LinedUp));
                    var massLate = attList.Count(a => a.DayOfWeek == DayOfWeek.Sunday && a.AttendedMass && a.MassStatus == AttendanceStatus.Late);
                    var massRate = attendances.Any()
                        ? Math.Min(100.0, ((massPresent + massLate * 0.8) / totalSunMassSessions) * 100.0)
                        : 100.0;

                    var classPresent = attList.Count(a => a.ClassAttended && a.ClassStatus == AttendanceStatus.Present);
                    var classLate = attList.Count(a => a.ClassAttended && a.ClassStatus == AttendanceStatus.Late);
                    var classRate = attendances.Any()
                        ? Math.Min(100.0, ((classPresent + classLate * 0.8) / totalClassSessions) * 100.0)
                        : 100.0;

                    var combinedAttRate = Math.Round((massRate + classRate) / 2.0, 1);

                    var hk1Dict = e.GradeRecords.Where(r => hk1Configs.Any(c => c.Id == r.GradeConfigurationId))
                                               .ToDictionary(r => r.GradeConfigurationId, r => r.Score);
                    var sem1Avg = _gradeService.CalculateSemesterAverage(hk1Dict, hk1Configs);

                    var hk2Dict = e.GradeRecords.Where(r => hk2Configs.Any(c => c.Id == r.GradeConfigurationId))
                                               .ToDictionary(r => r.GradeConfigurationId, r => r.Score);
                    var sem2Avg = _gradeService.CalculateSemesterAverage(hk2Dict, hk2Configs);

                    var yearAvg = _gradeService.CalculateYearAverage(sem1Avg, sem2Avg);
                    var (rank, eligible) = _gradeService.EvaluateStudent(yearAvg, combinedAttRate, targetClass.GradeLevel);

                    return new PrintStudentItemViewModel
                    {
                        StudentId = e.StudentId,
                        StudentCode = e.Student.StudentCode,
                        ChristianName = e.Student.ChristianName,
                        FullName = $"{e.Student.FirstName} {e.Student.LastName}".Trim(),
                        DateOfBirth = e.Student.DateOfBirth,
                        Gender = e.Student.Gender ?? "Nam",
                        Semester1Average = sem1Avg,
                        Semester2Average = sem2Avg,
                        YearAverage = yearAvg,
                        AcademicRank = rank,
                        AttendanceRate = combinedAttRate,
                        IsEligibleForSacrament = eligible
                    };
                }).ToList();

            return new BatchPrintViewModel
            {
                ClassId = targetClass.Id,
                ClassName = targetClass.Name,
                GradeLevel = targetClass.GradeLevel,
                AcademicYearName = targetClass.AcademicYear.Name,
                Students = studentItems
            };
        }

        private async Task<bool> HasAccessToClassAsync(ClassRoom targetClass)
        {
            if (User.IsInRole(UserRole.Admin) ||
                User.IsInRole(UserRole.SpiritualDirector) ||
                User.IsInRole(UserRole.ExecutiveBoard))
            {
                return true;
            }

            if (User.IsInRole(UserRole.BranchHead))
            {
                var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;
                if (!string.IsNullOrWhiteSpace(managedGrade) &&
                    string.Equals(targetClass.GradeLevel, managedGrade, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            var userIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!long.TryParse(userIdStr, out var uid)) return false;

            return await _context.ClassTeachers
                .AnyAsync(ct => ct.ClassRoomId == targetClass.Id && ct.UserId == uid);
        }

        private static bool IsSacramentClass(string? className, string? gradeLevel)
        {
            var normalizedName = (className ?? string.Empty).Normalize(System.Text.NormalizationForm.FormD);
            var sb = new System.Text.StringBuilder();
            foreach (var ch in normalizedName)
            {
                if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
                    sb.Append(ch);
            }
            var clean = sb.ToString().Normalize(System.Text.NormalizationForm.FormC).Replace('đ', 'd').Replace('Đ', 'D').ToUpperInvariant();

            var normalizedGrade = (gradeLevel ?? string.Empty).Normalize(System.Text.NormalizationForm.FormD);
            sb.Clear();
            foreach (var ch in normalizedGrade)
            {
                if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
                    sb.Append(ch);
            }
            var grade = sb.ToString().Normalize(System.Text.NormalizationForm.FormC).Replace('đ', 'd').Replace('Đ', 'D').ToUpperInvariant();

            return clean.Contains("RUOC LE 2") || clean.StartsWith("RL2") || clean.Contains("RL 2") ||
                   clean.Contains("THEM SUC 3") || clean.StartsWith("TS3") || clean.Contains("TS 3") ||
                   clean.Contains("BAO DONG 3") || clean.StartsWith("BD3") || clean.Contains("BD 3") ||
                   clean.Contains("DU BI 4") || clean.StartsWith("DB4") || clean.Contains("DB 4") ||
                   grade.Contains("DU BI");
        }
    }
}