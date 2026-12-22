using ClosedXML.Excel;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Extensions;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.ViewModels;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace ManagerStudentCaltholic.Controllers
{
    [Authorize(Policy = "RequireStaff")]
    public class AttendanceController : Controller
    {
        private readonly ParishDbContext _context;
        private readonly ILogger<AttendanceController> _logger;
        private readonly IRedisAttendanceService _redisAttendance;
        private readonly IAttendanceDisputeService _disputeService;
        private readonly ICacheService _cache;

        private static readonly TimeSpan CurrentYearCacheTtl = TimeSpan.FromHours(12);
        private static readonly TimeSpan MetadataCacheTtl = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan OfflineStudentsCacheTtl = TimeSpan.FromMinutes(5);

        private long CurrentUserId =>
            long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

        private bool IsLeadership =>
            User.IsInRole(UserRole.Admin) ||
            User.IsInRole(UserRole.SpiritualDirector) ||
            User.IsInRole(UserRole.ExecutiveBoard);

        private string CurrentOperatorName
        {
            get
            {
                var fullName = User.FindFirst("FullName")?.Value;
                var username = User.Identity?.Name;
                if (!string.IsNullOrWhiteSpace(fullName) && !string.IsNullOrWhiteSpace(username))
                {
                    return $"{fullName} ({username})";
                }
                return !string.IsNullOrWhiteSpace(fullName)
                    ? fullName
                    : (!string.IsNullOrWhiteSpace(username) ? username : "GLV");
            }
        }

        private string? CurrentClientIp => HttpContext.Connection.RemoteIpAddress?.ToString();

        public AttendanceController(
            ParishDbContext context,
            ILogger<AttendanceController> logger,
            IRedisAttendanceService redisAttendance,
            IAttendanceDisputeService disputeService,
            ICacheService cache)
        {
            _context = context;
            _logger = logger;
            _redisAttendance = redisAttendance;
            _disputeService = disputeService;
            _cache = cache;
        }

        /// <summary>
        /// 1. GET: /Attendance/Index (TASK-401)
        /// </summary>
        /// <param name="classId"></param>
        /// <param name="date"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IActionResult> Index(int? classId, DateTime? date)
        {
            var inputDate = date ?? VietnamTimeHelper.Today;
            var targetDate = VietnamTimeHelper.NormalizeBusinessDateUtcKind(inputDate);

            // Lấy niên khóa đang chạy (ưu tiên Redis Cache)
            var currentYear = await GetCurrentAcademicYearAsync();
            var yearId = currentYear?.Id ?? 0;

            // 1. Khởi tạo truy vấn danh sách lớp của niên khóa
            // P2-SEC-01 FIX: Chỉ lấy các lớp nằm trong phạm vi phân quyền của người dùng (kể cả Teacher)
            var classes = await GetAuthorizedClassesAsync(yearId);

            ViewBag.Classes = classes;
            ViewBag.SelectedDate = targetDate.ToString("yyyy-MM-dd");

            if (!classes.Any())
            {
                TempData["ErrorMessage"] = "Bạn chưa được phân công phụ trách lớp học nào trong niên khóa hiện tại.";
                return View(new ClassAttendanceSheetViewModel { AttendanceDate = targetDate });
            }

            // Chặn truy cập chéo lớp nếu tự truyền classId qua URL
            if (classId.HasValue && !classes.Any(c => c.Id == classId.Value))
            {
                return Forbid();
            }

            var selectedClassId = classId ?? classes.First().Id;
            var targetClass = classes.First(c => c.Id == selectedClassId);
            ViewBag.SelectedClassId = targetClass.Id;

            var viewModel = await _redisAttendance.GetOrLoadClassSheetAsync(targetClass.Id, targetDate);
            ViewBag.SessionContext = await _redisAttendance.GetOrLoadSessionContextAsync(targetClass.Id, targetDate);
            ViewBag.PendingDisputesCount = await _disputeService.GetPendingDisputeCountForClassAsync(targetClass.Id);
            return View(viewModel);

            //var enrollmentIds = enrollments.Select(e => e.Id).ToList();

            //// Nạp thông tin điểm danh trong ngày đã có trong CSDL
            //var attendances = await _context.Attendances
            //    .Where(a => enrollmentIds.Contains(a.EnrollmentId) && a.AttendanceDate == targetDate)
            //    .AsNoTracking()
            //    .ToDictionaryAsync(a => a.EnrollmentId);

            //var studentRows = enrollments.Select(e =>
            //{
            //    attendances.TryGetValue(e.Id, out var att);
            //    return new StudentAttendanceRowItem
            //    {
            //        EnrollmentId = e.Id,
            //        StudentId = e.StudentId,
            //        StudentCode = e.Student.StudentCode,
            //        ChristianName = e.Student.ChristianName,
            //        FullName = $"{e.Student.FirstName} {e.Student.LastName}".Trim(),
            //        Gender = e.Student.Gender,
            //        AttendedMass = att?.AttendedMass ?? false,
            //        MassStatus = att?.MassStatus ?? AttendanceStatus.AbsentUnpermitted,
            //        MassCheckInTime = att?.MassCheckInTime,
            //        ClassAttended = att?.ClassAttended ?? false,
            //        ClassStatus = att?.ClassStatus ?? AttendanceStatus.AbsentUnpermitted,
            //        ClassCheckInTime = att?.ClassCheckInTime,
            //        IsMakeUp = att?.IsMakeUp ?? false,
            //        Note = att?.Note
            //    };
            //}).ToList();

            //var viewModel = new ClassAttendanceSheetViewModel
            //{
            //    ClassId = targetClass.Id,
            //    ClassName = targetClass.Name,
            //    GradeLevel = targetClass.GradeLevel,
            //    AttendanceDate = targetDate,
            //    Students = studentRows
            //};

            //return View(viewModel);
        }


        /// <summary>
        /// 2. POST: /Attendance/SaveBatch (P2-LOG-16 / TASK-INF-08: Lưu Redis + Flush riêng đúng lớp này xuống PostgreSQL)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(SecurityExtensions.PolicyQrAttendance)]
        public async Task<IActionResult> SaveBatch([FromBody] AttendanceBatchSubmitDto request)
        {
            if (request == null || !request.Items.Any())
            {
                return Json(new { success = false, message = "Không có dữ liệu điểm danh nào được gửi lên." });
            }

            if (!await CanAccessClassAsync(request.ClassId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền điểm danh cho lớp này." });
            }

            // SEC-APP-02: Chặn tài khoản có LinkedStudentId tự điểm danh chính mình trong lô điểm danh
            var linkedStudentId = await StaffSelfActionGuard.GetLinkedStudentIdAsync(_context, _cache, CurrentUserId);
            if (linkedStudentId.HasValue && linkedStudentId.Value > 0)
            {
                var submittedEnrollmentIds = request.Items.Select(i => i.EnrollmentId).Distinct().ToList();
                bool containsSelf = await _context.Enrollments
                    .AsNoTracking()
                    .AnyAsync(e => submittedEnrollmentIds.Contains(e.Id) && e.StudentId == linkedStudentId.Value);

                if (containsSelf)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        success = false,
                        message = "Bạn không thể tự điểm danh cho chính hồ sơ thiếu nhi của mình."
                    });
                }
            }

            try
            {
                request.AttendanceDate = VietnamTimeHelper.NormalizeBusinessDateUtcKind(request.AttendanceDate);
                request.ModifiedBy = CurrentOperatorName;
                request.IpAddress = CurrentClientIp;

                // 1. Lưu cập nhật lên bộ nhớ đệm Redis
                var (success, message) = await _redisAttendance.SaveBatchToRedisAsync(request);
                if (success)
                {
                    // 2. Đồng bộ tức thì (Write-Through) chỉ đúng lớp vừa lưu xuống PostgreSQL (không chặn các lớp khác đang quét QR)
                    await _redisAttendance.FlushClassToDatabaseAsync(request.ClassId, request.AttendanceDate);
                }

                return Json(new { success, message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi lưu điểm danh cho Lớp ID: {ClassId}", request.ClassId);
                return Json(new { success = false, message = "Đã xảy ra lỗi khi lưu dữ liệu điểm danh." });
            }
        }

        /// <summary>
        /// 2B. POST: /Attendance/QuickUpdateSingle (Cập nhật tức thì trạng thái đi học / đi lễ & lý do của 1 học sinh)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(SecurityExtensions.PolicyQrAttendance)]
        public async Task<IActionResult> QuickUpdateSingle([FromBody] AttendanceSingleUpdateDto request)
        {
            if (request == null || request.EnrollmentId <= 0 || request.ClassId <= 0)
            {
                return Json(new { success = false, message = "Dữ liệu cập nhật điểm danh không hợp lệ." });
            }

            if (!await CanAccessClassAsync(request.ClassId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền điểm danh cho lớp này." });
            }

            var targetEnrollment = await _context.Enrollments
                .AsNoTracking()
                .Where(e => e.Id == request.EnrollmentId)
                .Select(e => new { e.Id, e.StudentId, e.ClassRoomId })
                .FirstOrDefaultAsync();

            if (targetEnrollment == null || targetEnrollment.ClassRoomId != request.ClassId)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Học sinh không thuộc lớp được chỉ định." });
            }

            // SEC-APP-02: Chặn tự điểm danh chính mình
            var linkedStudentId = await StaffSelfActionGuard.GetLinkedStudentIdAsync(_context, _cache, CurrentUserId);
            if (StaffSelfActionGuard.IsSelfStudentAction(linkedStudentId, targetEnrollment.StudentId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    message = "Bạn không thể tự điểm danh cho chính hồ sơ thiếu nhi của mình."
                });
            }

            try
            {
                request.AttendanceDate = VietnamTimeHelper.NormalizeBusinessDateUtcKind(request.AttendanceDate);
                request.ModifiedBy = CurrentOperatorName;
                request.IpAddress = CurrentClientIp;

                var (success, message, updatedRow) = await _redisAttendance.QuickUpdateSingleAttendanceAsync(request);
                return Json(new
                {
                    success,
                    message,
                    data = updatedRow == null ? null : new
                    {
                        enrollmentId = updatedRow.EnrollmentId,
                        studentId = updatedRow.StudentId,
                        studentCode = updatedRow.StudentCode,
                        fullName = updatedRow.FullName,
                        classAttended = updatedRow.ClassAttended,
                        classStatus = updatedRow.ClassStatus,
                        attendedMass = updatedRow.AttendedMass,
                        massStatus = updatedRow.MassStatus,
                        note = updatedRow.Note
                    }
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi cập nhật tức thì điểm danh cho EnrollmentId: {EnrollmentId}, ClassId: {ClassId}",
                    request.EnrollmentId, request.ClassId);
                return Json(new { success = false, message = "Đã xảy ra lỗi khi lưu trạng thái điểm danh." });
            }
        }

        /// <summary>
        /// GET: /Attendance/ScanQr (TASK-406 - Màn hình quét QR)
        /// </summary>
        /// <returns></returns>
        [HttpGet]
        public async Task<IActionResult> ScanQr()
        {
            var currentYear = await GetCurrentAcademicYearAsync();
            ViewBag.AcademicYearName = currentYear?.Name ?? "Chưa kích hoạt niên khóa";

            // Mặc định AUTO để tự động nhận diện Thánh Lễ / Giờ học Giáo lý theo đúng khung giờ quét
            ViewBag.RecommendedSessionMode = "AUTO";

            return View();
        }

        /// <summary>
        /// POST: /Attendance/ScanCheckIn (TASK-INF-08: Quét QR ưu tiên 100% trên Redis O(1) + Write-Behind theo lô ~5s xuống PostgreSQL,
        /// tự động Fallback ghi trực tiếp 1 dòng xuống PostgreSQL nếu Redis sự cố; KHÔNG chặn mỗi lượt quét bằng Sync cả lớp).
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(SecurityExtensions.PolicyQrAttendance)]
        public async Task<IActionResult> ScanCheckIn([FromBody] QrScanRequestDto request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.StudentCode))
            {
                return Json(new QrScanResponseDto
                {
                    Success = false,
                    Message = "Mã QR không hợp lệ hoặc để trống!"
                });
            }

            try
            {
                request.ModifiedBy = CurrentOperatorName;
                request.IpAddress = CurrentClientIp;

                var response = await _redisAttendance.ProcessQrCheckInViaRedisAsync(request, User);
                if (response.IsForbidden)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, response);
                }

                return Json(response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi xử lý quét mã QR cho mã: {Code}", request.StudentCode);
                return Json(new QrScanResponseDto
                {
                    Success = false,
                    StudentCode = request.StudentCode,
                    Message = "Lỗi hệ thống khi lưu kết quả quét QR."
                });
            }
        }

        /// <summary>
        /// POST: /Attendance/UndoScanCheckIn (TASK-P5-04.3: Hoàn tác lượt quét QR trong vòng 5 giây)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(SecurityExtensions.PolicyQrAttendance)]
        public async Task<IActionResult> UndoScanCheckIn([FromBody] UndoScanRequestDto request)
        {
            if (request == null || request.EnrollmentId <= 0)
            {
                return Json(new { success = false, message = "Dữ liệu yêu cầu hoàn tác không hợp lệ." });
            }

            var targetEnrollment = await _context.Enrollments
                .AsNoTracking()
                .Where(e => e.Id == request.EnrollmentId)
                .Select(e => new { e.Id, e.StudentId, e.ClassRoomId })
                .FirstOrDefaultAsync();

            if (targetEnrollment == null)
            {
                return BadRequest(new { success = false, message = "Không tìm thấy hồ sơ thiếu nhi để hoàn tác." });
            }

            if (request.ClassId > 0 && request.ClassId != targetEnrollment.ClassRoomId)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Học sinh không thuộc lớp được chỉ định." });
            }

            request.ClassId = targetEnrollment.ClassRoomId;

            if (!await CanAccessClassAsync(request.ClassId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền hoàn tác điểm danh cho lớp này." });
            }

            // SEC-APP-02: Chặn tài khoản có LinkedStudentId tự hoàn tác điểm danh của chính mình
            var linkedStudentId = await StaffSelfActionGuard.GetLinkedStudentIdAsync(_context, _cache, CurrentUserId);
            if (StaffSelfActionGuard.IsSelfStudentAction(linkedStudentId, targetEnrollment.StudentId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không thể tự hoàn tác điểm danh cho chính mình." });
            }

            try
            {
                request.ModifiedBy = CurrentOperatorName;
                request.IpAddress = CurrentClientIp;

                var (success, message, isForbidden) = await _redisAttendance.UndoScanCheckInAsync(request, User);
                if (isForbidden)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message });
                }

                return Json(new { success, message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi hoàn tác lượt quét QR cho EnrollmentId: {EnrollmentId}", request.EnrollmentId);
                return Json(new { success = false, message = "Lỗi hệ thống khi hoàn tác lượt quét QR." });
            }
        }

        #region Thong ke
        /// <summary>
        /// GET: /Attendance/Statistics?classId=... (TASK-411: Báo cáo Thống kê)
        /// </summary>
        /// <param name="classId"></param>
        /// <returns></returns>
        [HttpGet]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
        public async Task<IActionResult> Statistics(int? classId)
        {
            var currentYear = await GetCurrentAcademicYearAsync();
            var yearId = currentYear?.Id ?? 0;

            var classesQuery = _context.Classes.AsNoTracking().Where(c => c.AcademicYearId == yearId);

            // Lọc theo khối nếu là BranchHead
            if (User.IsInRole(UserRole.BranchHead))
            {
                var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;
                if (string.IsNullOrWhiteSpace(managedGrade))
                {
                    // SEC-08 FIX: Trưởng khối chưa được phân công khối nào thì không trả về dữ liệu toàn trường
                    classesQuery = classesQuery.Where(_ => false);
                }
                else
                {
                    classesQuery = classesQuery.Where(c => c.GradeLevel == managedGrade);
                }
            }
            var classes = await classesQuery.OrderBy(c => c.GradeLevel).ThenBy(c => c.Name).ToListAsync();
            ViewBag.Classes = classes;

            // Chặn xem chéo / fail-closed khi BranchHead chưa gán khối
            if (classId.HasValue && !await CanAccessClassAsync(classId.Value))
            {
                return Forbid();
            }

            if (!classes.Any())
            {
                return View(new AttendanceStatisticsViewModel());
            }

            var targetClassId = classId ?? classes.First().Id;
            var targetClass = classes.FirstOrDefault(c => c.Id == targetClassId) ?? classes.First();
            ViewBag.SelectedClassId = targetClass.Id;

            // Danh sách học sinh trong lớp (Projection gọn + AsNoTracking)
            var enrollments = await _context.Enrollments
                .AsNoTracking()
                .Where(e => e.ClassRoomId == targetClass.Id && e.Student.IsActive)
                .OrderBy(e => e.Student.StudentCode).ThenBy(e => e.Student.LastName)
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

            // PERF-05: Đẩy phép đếm thống kê chuyên cần năm xuống PostgreSQL bằng GroupBy
            var groupedStats = enrollmentIds.Count > 0
                ? await _context.Attendances
                    .AsNoTracking()
                    .Where(a => enrollmentIds.Contains(a.EnrollmentId))
                    .GroupBy(a => new
                    {
                        a.EnrollmentId,
                        a.DayOfWeek,
                        a.AttendedMass,
                        a.MassStatus,
                        a.ClassAttended,
                        a.ClassStatus
                    })
                    .Select(g => new AttendanceStatGroupProjection
                    {
                        EnrollmentId = g.Key.EnrollmentId,
                        DayOfWeek = g.Key.DayOfWeek,
                        AttendedMass = g.Key.AttendedMass,
                        MassStatus = g.Key.MassStatus,
                        ClassAttended = g.Key.ClassAttended,
                        ClassStatus = g.Key.ClassStatus,
                        Count = g.Count()
                    })
                    .ToListAsync()
                : new List<AttendanceStatGroupProjection>();

            var statsByEnrollment = groupedStats.ToLookup(x => x.EnrollmentId);

            // Tổng số buổi lễ và buổi học đã diễn ra (tính scalar trên PostgreSQL)
            int distinctSunMassDates = 0;
            int distinctThuMassDates = 0;
            int distinctClassDates = 0;

            if (enrollmentIds.Count > 0)
            {
                var baseAttQuery = _context.Attendances
                    .AsNoTracking()
                    .Where(a => enrollmentIds.Contains(a.EnrollmentId));

                distinctSunMassDates = await baseAttQuery
                    .Where(a => a.DayOfWeek == DayOfWeek.Sunday && (a.AttendedMass || a.MassStatus != AttendanceStatus.AbsentUnpermitted))
                    .Select(a => a.AttendanceDate)
                    .Distinct()
                    .CountAsync();

                distinctThuMassDates = await baseAttQuery
                    .Where(a => a.DayOfWeek == DayOfWeek.Thursday && (a.AttendedMass || a.MassStatus != AttendanceStatus.AbsentUnpermitted))
                    .Select(a => a.AttendanceDate)
                    .Distinct()
                    .CountAsync();

                distinctClassDates = await baseAttQuery
                    .Where(a => a.ClassAttended || a.ClassStatus != AttendanceStatus.AbsentUnpermitted)
                    .Select(a => a.AttendanceDate)
                    .Distinct()
                    .CountAsync();
            }

            var totalMassSessions = Math.Max(1, distinctSunMassDates);
            var totalThuMassSessions = Math.Max(1, distinctThuMassDates);
            var totalClassSessions = Math.Max(1, distinctClassDates);

            var statRows = enrollments.Select(e =>
            {
                int massPresent = 0, massLinedUp = 0, massLate = 0, massAbsPermitted = 0, massAbsUnpermitted = 0;
                int massThuPresent = 0, massThuAbsPermitted = 0, massThuAbsUnpermitted = 0;
                int classPresent = 0, classLate = 0, classAbsPermitted = 0, classAbsUnpermitted = 0;

                foreach (var g in statsByEnrollment[e.Id])
                {
                    if (g.DayOfWeek == DayOfWeek.Sunday)
                    {
                        if (g.AttendedMass && g.MassStatus == AttendanceStatus.Present) massPresent += g.Count;
                        if (g.AttendedMass && g.MassStatus == AttendanceStatus.LinedUp) massLinedUp += g.Count;
                        if (g.AttendedMass && g.MassStatus == AttendanceStatus.Late) massLate += g.Count;
                        if (g.MassStatus == AttendanceStatus.AbsentPermitted) massAbsPermitted += g.Count;
                        if (g.MassStatus == AttendanceStatus.AbsentUnpermitted) massAbsUnpermitted += g.Count;

                        if (g.ClassAttended && g.ClassStatus == AttendanceStatus.Present) classPresent += g.Count;
                        if (g.ClassAttended && g.ClassStatus == AttendanceStatus.Late) classLate += g.Count;
                        if (g.ClassStatus == AttendanceStatus.AbsentPermitted) classAbsPermitted += g.Count;
                        if (g.ClassStatus == AttendanceStatus.AbsentUnpermitted) classAbsUnpermitted += g.Count;
                    }
                    else if (g.DayOfWeek == DayOfWeek.Thursday)
                    {
                        if (g.AttendedMass && g.MassStatus == AttendanceStatus.Present) massThuPresent += g.Count;
                        if (g.MassStatus == AttendanceStatus.AbsentPermitted) massThuAbsPermitted += g.Count;
                        if (g.MassStatus == AttendanceStatus.AbsentUnpermitted) massThuAbsUnpermitted += g.Count;
                    }
                }

                // Tính % chuyên cần (Có mặt + 0.5 * Đi trễ)
                var massRate = Math.Min(100, Math.Round(((massPresent + massLinedUp + massLate * 0.8) / (double)totalMassSessions) * 100, 1));
                var massThuRate = distinctThuMassDates > 0
                    ? Math.Min(100, Math.Round((massThuPresent / (double)totalThuMassSessions) * 100, 1))
                    : 0;
                var classRate = Math.Min(100, Math.Round(((classPresent + classLate * 0.8) / (double)totalClassSessions) * 100, 1));

                return new StudentAttendanceStatRow
                {
                    StudentId = e.StudentId,
                    StudentCode = e.StudentCode,
                    ChristianName = e.ChristianName,
                    FullName = $"{e.FirstName} {e.LastName}".Trim(),
                    MassLinedUpCount = massLinedUp,
                    MassPresentCount = massPresent,
                    MassLateCount = massLate,
                    MassAbsentPermitted = massAbsPermitted,
                    MassAbsentUnpermitted = massAbsUnpermitted,
                    MassAttendanceRate = Math.Min(100, massRate),

                    MassThuPresentCount = massThuPresent,
                    MassThuAbsentPermitted = massThuAbsPermitted,
                    MassThuAbsentUnpermitted = massThuAbsUnpermitted,
                    MassThuAttendanceRate = Math.Min(100, massThuRate),

                    ClassPresentCount = classPresent,
                    ClassLateCount = classLate,
                    ClassAbsentPermitted = classAbsPermitted,
                    ClassAbsentUnpermitted = classAbsUnpermitted,
                    ClassAttendanceRate = Math.Min(100, classRate),

                    // Quy chuẩn lãnh bí tích: Cả 2 tỷ lệ >= 80%
                    IsEligibleForSacrament = false // IsEligibleForSacrament = (massRate >= 80.0 && classRate >= 80.0)
                };
            }).ToList();


            var viewModel = new AttendanceStatisticsViewModel
            {
                ClassId = targetClass.Id,
                ClassName = targetClass.Name,
                GradeLevel = targetClass.GradeLevel,
                AcademicYearName = currentYear?.Name ?? "",
                TotalMassSessions = totalMassSessions,
                TotalClassSessions = totalClassSessions,
                StudentStats = statRows
            };

            return View(viewModel);
        }

        /// <summary>
        /// GET: /Attendance/ExportStatisticsExcel?classId=... (TASK-413)
        /// </summary>
        /// <param name="classId"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IActionResult> ExportStatisticsExcel(int classId)
        {
            var targetClass = await _context.Classes
                .AsNoTracking()
                .Where(c => c.Id == classId)
                .Select(c => new
                {
                    c.Id,
                    c.Name,
                    c.GradeLevel,
                    AcademicYearName = c.AcademicYear.Name
                })
                .FirstOrDefaultAsync();

            if (targetClass == null) return NotFound("Không tìm thấy thông tin lớp học");

            // SEC-APP-01: Áp dụng kiểm tra quyền đồng nhất cho Leadership, BranchHead (fail-closed), Teacher (AcademicYearId), ProbationaryTeacher (loại Ca Chiều)
            if (!await CanAccessClassAsync(classId))
            {
                return Forbid();
            }

            var enrollments = await _context.Enrollments
                .AsNoTracking()
                .Where(e => e.ClassRoomId == classId && e.Student.IsActive)
                .OrderBy(e => e.Student.StudentCode).ThenBy(e => e.Student.LastName)
                .Select(e => new
                {
                    e.Id,
                    e.Student.StudentCode,
                    e.Student.ChristianName,
                    e.Student.FirstName,
                    e.Student.LastName
                })
                .ToListAsync();

            var enrollmentIds = enrollments.Select(e => e.Id).ToList();

            var allAttendances = await _context.Attendances
                .AsNoTracking()
                .Where(a => enrollmentIds.Contains(a.EnrollmentId))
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

            var attendancesByEnrollment = allAttendances.ToLookup(a => a.EnrollmentId);

            // Buổi lễ Chúa Nhật & Lễ Thứ 5
            var totalSundayMass = Math.Max(1, allAttendances.Where(a => a.DayOfWeek == DayOfWeek.Sunday && (a.AttendedMass || a.MassStatus != AttendanceStatus.AbsentUnpermitted)).Select(a => a.AttendanceDate).Distinct().Count());
            var totalThuMass = Math.Max(0, allAttendances.Where(a => a.DayOfWeek == DayOfWeek.Thursday && (a.AttendedMass || a.MassStatus != AttendanceStatus.AbsentUnpermitted)).Select(a => a.AttendanceDate).Distinct().Count());
            var totalClassSessions = Math.Max(1, allAttendances.Where(a => a.ClassAttended || a.ClassStatus != AttendanceStatus.AbsentUnpermitted).Select(a => a.AttendanceDate).Distinct().Count());

            using var workbook = new XLWorkbook();
            var worksheet = workbook.Worksheets.Add("BaoCaoChuyenCan");

            // 1. Tiêu đề chính
            worksheet.Cell("A1").Value = "BÁO CÁO CHUYÊN CẦN & XÉT ĐIỀU KIỆN LÃNH BÍ TÍCH";
            worksheet.Cell("A1").Style.Font.Bold = true;
            worksheet.Cell("A1").Style.Font.FontSize = 15;
            worksheet.Range("A1:P1").Merge().Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            worksheet.Cell("A2").Value = $"Lớp: {targetClass.Name} ({targetClass.GradeLevel}) - Niên khóa: {targetClass.AcademicYearName} - Sĩ số: {enrollments.Count} em";
            worksheet.Cell("A2").Style.Font.Italic = true;
            worksheet.Range("A2:P2").Merge().Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            // 2. Dòng Header 1
            int hRow1 = 4;
            int hRow2 = 5;

            worksheet.Cell(hRow1, 1).Value = "STT";
            worksheet.Range(hRow1, 1, hRow2, 1).Merge();

            worksheet.Cell(hRow1, 2).Value = "Mã QR";
            worksheet.Range(hRow1, 2, hRow2, 2).Merge();

            worksheet.Cell(hRow1, 3).Value = "Tên Thánh, Họ và Tên";
            worksheet.Range(hRow1, 3, hRow2, 3).Merge();

            // Khối Lễ CN (Cột 4 -> 7)
            worksheet.Cell(hRow1, 4).Value = $"CHUYÊN CẦN LỄ CHÚA NHẬT ({totalSundayMass} buổi)";
            worksheet.Range(hRow1, 4, hRow1, 7).Merge().Style.Fill.BackgroundColor = XLColor.FromArgb(230, 245, 230);

            // Khối Lễ T5 (Cột 8 -> 11)
            worksheet.Cell(hRow1, 8).Value = $"CHUYÊN CẦN LỄ THỨ NĂM ({totalThuMass} buổi)";
            worksheet.Range(hRow1, 8, hRow1, 11).Merge().Style.Fill.BackgroundColor = XLColor.FromArgb(235, 245, 240);

            // Khối Học Giáo Lý (Cột 12 -> 15)
            worksheet.Cell(hRow1, 12).Value = $"CHUYÊN CẦN HỌC GIÁO LÝ ({totalClassSessions} buổi)";
            worksheet.Range(hRow1, 12, hRow1, 15).Merge().Style.Fill.BackgroundColor = XLColor.FromArgb(225, 238, 255);

            worksheet.Cell(hRow1, 16).Value = "Xét Bí Tích";
            worksheet.Range(hRow1, 16, hRow2, 16).Merge();

            // Dòng Header 2 (tiêu đề con)
            string[] subHeaders = { "Có mặt", "Trễ", "Vắng", "% Lễ", "Có mặt", "Trễ", "Vắng", "% Lễ", "Có mặt", "Trễ", "Vắng", "% Học" };
            for (int i = 0; i < subHeaders.Length; i++)
            {
                worksheet.Cell(hRow2, 4 + i).Value = subHeaders[i];
            }

            // Format Headers
            var headerRange = worksheet.Range(hRow1, 1, hRow2, 16);
            headerRange.Style.Font.Bold = true;
            headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            headerRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            headerRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;

            // 3. Đổ dữ liệu học sinh
            int currRow = 6;
            int stt = 1;

            foreach (var e in enrollments)
            {
                var attList = attendancesByEnrollment[e.Id].ToList();

                // Lễ CN
                var sunAtt = attList.Where(a => a.DayOfWeek == DayOfWeek.Sunday).ToList();
                var sunPresent = sunAtt.Count(a => a.AttendedMass && a.MassStatus == AttendanceStatus.Present);
                var sunLate = sunAtt.Count(a => a.AttendedMass && a.MassStatus == AttendanceStatus.Late);
                var sunAbsent = sunAtt.Count(a => a.MassStatus == AttendanceStatus.AbsentPermitted || a.MassStatus == AttendanceStatus.AbsentUnpermitted);
                var sunRate = Math.Min(100.0, Math.Round(((sunPresent + sunLate * 0.8) / (double)totalSundayMass) * 100, 1));

                // Lễ T5
                var thuAtt = attList.Where(a => a.DayOfWeek == DayOfWeek.Thursday).ToList();
                var thuPresent = thuAtt.Count(a => a.AttendedMass && a.MassStatus == AttendanceStatus.Present);
                var thuLate = thuAtt.Count(a => a.AttendedMass && a.MassStatus == AttendanceStatus.Late);
                var thuAbsent = thuAtt.Count(a => a.MassStatus == AttendanceStatus.AbsentPermitted || a.MassStatus == AttendanceStatus.AbsentUnpermitted);
                var thuRate = totalThuMass > 0 ? Math.Min(100.0, Math.Round(((thuPresent + thuLate * 0.8) / (double)totalThuMass) * 100, 1)) : 0;

                // Giờ học
                var classPresent = attList.Count(a => a.ClassAttended && a.ClassStatus == AttendanceStatus.Present);
                var classLate = attList.Count(a => a.ClassAttended && a.ClassStatus == AttendanceStatus.Late);
                var classAbsent = attList.Count(a => a.ClassStatus == AttendanceStatus.AbsentPermitted || a.ClassStatus == AttendanceStatus.AbsentUnpermitted);
                var classRate = Math.Min(100.0, Math.Round(((classPresent + classLate * 0.8) / (double)totalClassSessions) * 100, 1));

                var isEligible = (sunRate >= 80.0 && classRate >= 80.0);

                worksheet.Cell(currRow, 1).Value = stt++;
                worksheet.Cell(currRow, 2).Value = e.StudentCode;
                worksheet.Cell(currRow, 3).Value = $"{e.ChristianName} {e.FirstName} {e.LastName}".Trim();

                // Lễ CN
                worksheet.Cell(currRow, 4).Value = sunPresent;
                worksheet.Cell(currRow, 5).Value = sunLate;
                worksheet.Cell(currRow, 6).Value = sunAbsent;
                worksheet.Cell(currRow, 7).Value = $"{sunRate}%";

                // Lễ T5
                worksheet.Cell(currRow, 8).Value = thuPresent;
                worksheet.Cell(currRow, 9).Value = thuLate;
                worksheet.Cell(currRow, 10).Value = thuAbsent;
                worksheet.Cell(currRow, 11).Value = $"{thuRate}%";

                // Giờ Học
                worksheet.Cell(currRow, 12).Value = classPresent;
                worksheet.Cell(currRow, 13).Value = classLate;
                worksheet.Cell(currRow, 14).Value = classAbsent;
                worksheet.Cell(currRow, 15).Value = $"{classRate}%";

                // Xét Bí Tích
                worksheet.Cell(currRow, 16).Value = isEligible ? "ĐỦ ĐIỀU KIỆN" : "CHƯA ĐỦ ĐK";

                // Style màu cho cột kết quả
                if (isEligible)
                {
                    worksheet.Cell(currRow, 16).Style.Font.FontColor = XLColor.Green;
                    worksheet.Cell(currRow, 16).Style.Font.Bold = true;
                }
                else
                {
                    worksheet.Cell(currRow, 16).Style.Font.FontColor = XLColor.Red;
                }

                // Căn lề
                for (int c = 1; c <= 16; c++)
                {
                    worksheet.Cell(currRow, c).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    if (c != 3)
                    {
                        worksheet.Cell(currRow, c).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    }
                }

                currRow++;
            }

            worksheet.Columns().AdjustToContents();

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            var content = stream.ToArray();
            var fileName = $"BaoCao_ChuyenCan_{targetClass.Name.Replace(" ", "_")}.xlsx";

            return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }
        #endregion

        /// <summary>
        /// 
        /// </summary>
        /// <param name="studentId"></param>
        /// <param name="date"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IActionResult> GetAuditHistory(long studentId, DateTime date)
        {
            if (studentId <= 0)
            {
                return BadRequest(new { success = false, message = "Mã thiếu nhi không hợp lệ." });
            }

            var targetDate = VietnamTimeHelper.NormalizeBusinessDateUtcKind(date);

            // SEC-APP-01: Kiểm tra phạm vi lớp/khối/Ca Sáng của caller đối với thiếu nhi trước khi trả dữ liệu kiểm toán
            List<int>? authorizedStudentClassIds = null;
            if (!IsLeadership)
            {
                var currentYear = await GetCurrentAcademicYearAsync();
                var studentClassIds = await _context.Enrollments
                    .AsNoTracking()
                    .Where(e => e.StudentId == studentId &&
                                (currentYear == null || e.ClassRoom.AcademicYearId == currentYear.Id || e.AcademicYearId == currentYear.Id))
                    .Select(e => e.ClassRoomId)
                    .Distinct()
                    .ToListAsync();

                authorizedStudentClassIds = new List<int>();
                foreach (var cid in studentClassIds)
                {
                    if (await CanAccessClassAsync(cid))
                    {
                        authorizedStudentClassIds.Add(cid);
                    }
                }

                if (authorizedStudentClassIds.Count == 0)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        success = false,
                        message = "Bạn không có quyền xem lịch sử điểm danh của thiếu nhi này."
                    });
                }
            }

            // 1. Tìm thông tin học sinh (Projection gọn + AsNoTracking)
            var student = await _context.Students
                .AsNoTracking()
                .Where(s => s.Id == studentId)
                .Select(s => new { s.Id, s.ChristianName, s.FirstName, s.LastName })
                .FirstOrDefaultAsync();

            if (student == null)
            {
                return Json(new { success = false, message = "Không tìm thấy hồ sơ thiếu nhi." });
            }

            var studentFullName = $"{student.ChristianName} {student.FirstName} {student.LastName}".Trim();

            // 2. Tìm bản ghi điểm danh trong ngày (thuộc lớp trong phạm vi phân quyền)
            var attendanceQuery = _context.Attendances
                .AsNoTracking()
                .Where(a => a.Enrollment.StudentId == studentId && a.AttendanceDate == targetDate);

            if (authorizedStudentClassIds != null)
            {
                attendanceQuery = attendanceQuery.Where(a => authorizedStudentClassIds.Contains(a.Enrollment.ClassRoomId));
            }

            var attendance = await attendanceQuery
                .Select(a => new
                {
                    a.Id,
                    a.AttendedMass,
                    a.MassStatus,
                    a.ClassAttended,
                    a.ClassStatus,
                    a.Note,
                    a.CreatedAt
                })
                .FirstOrDefaultAsync();

            var timeline = new List<AttendanceHistoryDto>();

            if (attendance != null)
            {
                // Tra cứu tất cả nhật ký kiểm toán từ bảng AttendanceAuditLogs
                var auditLogs = await _context.AttendanceAuditLogs
                    .AsNoTracking()
                    .Where(log => log.AttendanceId == attendance.Id)
                    .OrderByDescending(log => log.CreatedAt)
                    .ToListAsync();

                if (auditLogs.Any())
                {
                    foreach (var log in auditLogs)
                    {
                        timeline.Add(new AttendanceHistoryDto
                        {
                            StudentId = student.Id,
                            StudentName = studentFullName,
                            ActionType = log.ActionType,
                            ActionLabel = GetAuditActionLabel(log.ActionType),
                            Description = !string.IsNullOrEmpty(log.Reason)
                                ? log.Reason
                                : $"Thao tác {GetAuditActionLabel(log.ActionType)}",
                            OldValues = log.OldValues,
                            NewValues = log.NewValues,
                            PerformedBy = string.IsNullOrEmpty(log.ModifiedBy) ? "Hệ thống" : log.ModifiedBy,
                            IpAddress = log.IpAddress,
                            Timestamp = log.CreatedAt
                        });
                    }
                }
                else
                {
                    // Nếu chưa có audit log, hiển thị mốc tạo ban đầu
                    timeline.Add(new AttendanceHistoryDto
                    {
                        StudentId = student.Id,
                        StudentName = studentFullName,
                        ActionType = "CheckIn",
                        ActionLabel = GetAuditActionLabel("CheckIn"),
                        Description = attendance.AttendedMass ? "Quét mã QR điểm danh đầu giờ Lễ" : "Khởi tạo trạng thái điểm danh",
                        NewValues = RedisAttendanceService.FormatStateSnapshot(
                            attendance.AttendedMass, attendance.MassStatus,
                            attendance.ClassAttended, attendance.ClassStatus,
                            attendance.Note),
                        PerformedBy = "Hệ thống",
                        Timestamp = attendance.CreatedAt
                    });
                }
            }
            else
            {
                timeline.Add(new AttendanceHistoryDto
                {
                    StudentId = student.Id,
                    StudentName = studentFullName,
                    ActionType = "NoRecord",
                    ActionLabel = GetAuditActionLabel("NoRecord"),
                    Description = "Chưa có lượt ghi nhận điểm danh nào trong ngày này.",
                    PerformedBy = "Hệ thống",
                    Timestamp = DateTime.UtcNow
                });
            }

            return Json(new { success = true, data = timeline.OrderByDescending(t => t.Timestamp).ToList() });
        }

        private static string GetAuditActionLabel(string? actionType) =>
            (actionType ?? string.Empty).Trim().ToUpperInvariant() switch
            {
                "QUICK_UPDATE_CLASS" => "Cập nhật Đi học",
                "QUICK_UPDATE_MASS" => "Cập nhật Đi lễ",
                "QUICK_UPDATE_NOTE" => "Cập nhật Lý do/Ghi chú",
                "QUICK_UPDATE" => "Cập nhật trực tiếp",
                "BATCH_SAVE" => "Lưu Sổ Điểm Danh",
                "QR_SCAN" => "Quét mã QR",
                "QR_UNDO" => "Hoàn tác Quét QR",
                "MAKE_UP" or "MAKEUPAPPROVAL" => "Điểm danh bù",
                "DISPUTE_APPROVED" => "Duyệt báo sai sót PH",
                "EXCUSE_APPROVED" => "Duyệt đơn xin phép",
                "OFFLINE_QR_SYNC" => "Đồng bộ QR Offline",
                "OFFLINE_BATCH_SYNC" => "Đồng bộ Sổ lớp Offline",
                "AUTO_ABSENT" => "Tự động chốt vắng",
                "CHECKIN" => "Ghi nhận điểm danh",
                "NORECORD" => "Chưa có dữ liệu",
                var other => string.IsNullOrWhiteSpace(other) ? "Thao tác điểm danh" : other
            };

        [HttpGet]
        public async Task<IActionResult> MonthlySummary(int? classId, int? month, int? year)
        {
            var currentYear = await GetCurrentAcademicYearAsync();
            var yearId = currentYear?.Id ?? 0;

            // SEC-APP-01: Dùng bộ lọc thống nhất cho Leadership, BranchHead (fail-closed), Teacher (AcademicYearId), ProbationaryTeacher (loại Ca Chiều)
            var classes = await GetAuthorizedClassesAsync(yearId);

            ViewBag.Classes = classes;

            if (classId.HasValue && !classes.Any(c => c.Id == classId.Value))
            {
                return Forbid();
            }

            var selectedClass = classId.HasValue
                ? classes.FirstOrDefault(c => c.Id == classId.Value)
                : classes.FirstOrDefault();

            if (selectedClass == null)
            {
                return View(new MonthlyAttendanceReportViewModel());
            }

            var vnToday = VietnamTimeHelper.Today;
            var targetMonth = month.HasValue && month.Value >= 1 && month.Value <= 12 ? month.Value : vnToday.Month;
            var targetYear = year.HasValue && year.Value >= 2000 && year.Value <= 2100 ? year.Value : vnToday.Year;

            // 1. Lọc tất cả các ngày Thứ 5 và Chúa Nhật trong tháng được chọn
            var sessionDates = new List<MonthlyAttendanceSessionHeader>();
            var daysInMonth = DateTime.DaysInMonth(targetYear, targetMonth);
            for (int day = 1; day <= daysInMonth; day++)
            {
                var dt = new DateTime(targetYear, targetMonth, day);
                if (dt.DayOfWeek == DayOfWeek.Thursday || dt.DayOfWeek == DayOfWeek.Sunday)
                {
                    sessionDates.Add(new MonthlyAttendanceSessionHeader
                    {
                        Date = dt,
                        DayOfWeek = dt.DayOfWeek
                    });
                }
            }

            // 2. Lấy danh sách học sinh đã xếp vào lớp (AsNoTracking + Projection gọn)
            var enrollments = await _context.Enrollments
                .AsNoTracking()
                .Where(e => e.ClassRoomId == selectedClass.Id && e.Student.IsActive)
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

            // 3. Lấy dữ liệu điểm danh trong tháng của lớp (AsNoTracking + Projection gọn)
            var startDate = VietnamTimeHelper.NormalizeBusinessDateUtcKind(new DateTime(targetYear, targetMonth, 1));
            var endDate = VietnamTimeHelper.NormalizeBusinessDateUtcKind(new DateTime(targetYear, targetMonth, daysInMonth));

            var attendances = await _context.Attendances
                .AsNoTracking()
                .Where(a => enrollmentIds.Contains(a.EnrollmentId) &&
                            a.AttendanceDate >= startDate && a.AttendanceDate <= endDate)
                .Select(a => new
                {
                    a.EnrollmentId,
                    a.AttendanceDate,
                    a.ClassStatus,
                    a.ClassCheckInTime,
                    a.MassStatus,
                    a.MassCheckInTime
                })
                .ToListAsync();

            var attendancesByEnrollment = attendances.ToLookup(a => a.EnrollmentId);

            // 4. Tổ chức dữ liệu theo từng dòng học sinh
            var rows = new List<StudentMonthlyAttendanceRow>();
            foreach (var en in enrollments)
            {
                var row = new StudentMonthlyAttendanceRow
                {
                    StudentId = en.StudentId,
                    EnrollmentId = en.Id,
                    StudentCode = en.StudentCode,
                    ChristianName = en.ChristianName,
                    FullName = $"{en.FirstName} {en.LastName}".Trim()
                };

                var studentAttByDate = attendancesByEnrollment[en.Id]
                    .GroupBy(a => a.AttendanceDate.Date)
                    .ToDictionary(g => g.Key, g => g.First());

                foreach (var sess in sessionDates)
                {
                    studentAttByDate.TryGetValue(sess.Date.Date, out var att);
                    var statusDto = new StudentDailyStatusDto
                    {
                        Date = sess.Date,
                        DayOfWeek = sess.DayOfWeek
                    };

                    if (att != null)
                    {
                        if (sess.IsSunday)
                        {
                            statusDto.HasClassRecord = true;
                            statusDto.ClassStatus = att.ClassStatus;
                            statusDto.ClassCheckInTime = att.ClassCheckInTime;

                            statusDto.HasMassSunRecord = true;
                            statusDto.MassSunStatus = att.MassStatus;
                            statusDto.MassSunCheckInTime = att.MassCheckInTime;

                            // Cộng dồn thống kê Lễ Chúa Nhật
                            if (att.MassStatus == "LINED_UP") row.TotalMassSunInLine++;
                            else if (att.MassStatus == "PRESENT") row.TotalMassSunAttended++;
                            else if (att.MassStatus == "LATE") { row.TotalMassSunAttended++; row.TotalMassSunLate++; }
                            else row.TotalMassSunAbsent++;

                            // FIX: Cộng dồn thống kê Giờ Học Giáo Lý Chúa Nhật
                            if (att.ClassStatus == "PRESENT") row.TotalClassAttended++;
                            else if (att.ClassStatus == "LATE") { row.TotalClassAttended++; row.TotalClassLate++; }
                            else row.TotalClassAbsent++;
                        }
                        else
                        {
                            statusDto.HasMassThuRecord = true;
                            statusDto.MassThuStatus = att.MassStatus;
                            statusDto.MassThuCheckInTime = att.MassCheckInTime;

                            if (att.MassStatus == "PRESENT") row.TotalMassThuAttended++;
                            else row.TotalMassThuAbsent++;
                        }
                    }
                    else
                    {
                        // FIX: Phân biệt vắng Lễ Chúa Nhật và vắng Lễ Thứ Năm khi chưa có bản ghi
                        if (sess.IsSunday)
                        {
                            statusDto.ClassStatus = "ABSENT_UNPERMITTED";
                            row.TotalMassSunAbsent++;
                            row.TotalClassAbsent++;
                        }
                        else
                        {
                            row.TotalMassThuAbsent++;
                        }
                    }

                    row.DailyStatuses[sess.Date.Date] = statusDto;
                }

                rows.Add(row);
            }

            var viewModel = new MonthlyAttendanceReportViewModel
            {
                ClassId = selectedClass.Id,
                ClassName = selectedClass.Name,
                GradeLevel = selectedClass.GradeLevel,
                SelectedMonth = targetMonth,
                SelectedYear = targetYear,
                SessionDates = sessionDates,
                Rows = rows
            };

            return View(viewModel);
        }

        #region Attendance Rule Configuration
        /// <summary>
        /// 1. GET: /Attendance/GetClassRule?classId=... (Lấy quy ước tính điểm của lớp)
        /// </summary>
        /// <param name="classId"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IActionResult> GetClassRule(int classId)
        {
            var targetClass = await _context.Classes
                .AsNoTracking()
                .Where(c => c.Id == classId)
                .Select(c => new { c.Id, c.Name, c.AcademicYearId })
                .FirstOrDefaultAsync();
            if (targetClass == null) return NotFound(new { success = false, message = "Không tìm thấy lớp" });

            if (!await CanAccessClassAsync(classId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền xem quy ước của lớp này." });
            }

            // Kiểm tra quyền: Admin, Cha, BĐH hoặc GLV Chủ nhiệm của lớp
            var currentUserId = CurrentUserId;
            bool isLeadership = IsLeadership;

            bool isHeadTeacher = !isLeadership && await _context.ClassTeachers
                .AsNoTracking()
                .AnyAsync(ct => ct.ClassRoomId == classId &&
                                ct.UserId == currentUserId &&
                                ct.AcademicYearId == targetClass.AcademicYearId &&
                                ct.RoleInClass == "HEAD");

            var rule = await _context.AttendanceRuleConfigs
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.ClassRoomId == classId);
            if (rule == null)
            {
                rule = new AttendanceRuleConfig { ClassRoomId = classId };
            }

            return Json(new
            {
                success = true,
                data = new ClassAttendanceRuleDto
                {
                    ClassId = classId,
                    ClassName = targetClass.Name,
                    ThursdayMassWeightPercent = rule.ThursdayMassWeightPercent,
                    SundayMassWeightPercent = rule.SundayMassWeightPercent,
                    ClassWeightPercent = rule.ClassWeightPercent,
                    LateMultiplier = rule.LateMultiplier,
                    PermittedAbsentMultiplier = rule.PermittedAbsentMultiplier,
                    MakeUpBonusRate = rule.MakeUpBonusRate,
                    MinAttendanceRateForSacrament = rule.MinAttendanceRateForSacrament,
                    CanEdit = isLeadership || isHeadTeacher
                }
            });
        }

        // =========================================================================
        // 2. POST: /Attendance/SaveClassRule (GLV Chủ nhiệm lưu quy ước tính điểm)
        // =========================================================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveClassRule([FromBody] ClassAttendanceRuleDto dto)
        {
            if (dto == null || dto.ClassId <= 0) return Json(new { success = false, message = "Dữ liệu không hợp lệ" });

            var targetClass = await _context.Classes
                .AsNoTracking()
                .Where(c => c.Id == dto.ClassId)
                .Select(c => new { c.Id, c.AcademicYearId })
                .FirstOrDefaultAsync();
            if (targetClass == null) return NotFound(new { success = false, message = "Không tìm thấy lớp" });

            if (!await CanAccessClassAsync(dto.ClassId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền cấu hình quy ước của lớp này." });
            }

            if (dto.ThursdayMassWeightPercent < 0 || dto.SundayMassWeightPercent < 0 || dto.ClassWeightPercent < 0 ||
                dto.ThursdayMassWeightPercent + dto.SundayMassWeightPercent + dto.ClassWeightPercent != 100)
            {
                return Json(new { success = false, message = "Tổng tỷ trọng Thánh Lễ và Giờ Học phải bằng 100% và không được âm!" });
            }

            var currentUserId = CurrentUserId;
            bool isLeadership = IsLeadership;

            bool isHeadTeacher = !isLeadership && await _context.ClassTeachers
                .AsNoTracking()
                .AnyAsync(ct => ct.ClassRoomId == dto.ClassId &&
                                ct.UserId == currentUserId &&
                                ct.AcademicYearId == targetClass.AcademicYearId &&
                                ct.RoleInClass == "HEAD");

            if (!isLeadership && !isHeadTeacher)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Chỉ có Giáo lý viên Chủ nhiệm hoặc Ban Điều Hành mới được quyền cấu hình quy ước tính điểm của lớp này!" });
            }

            var rule = await _context.AttendanceRuleConfigs.FirstOrDefaultAsync(r => r.ClassRoomId == dto.ClassId);
            if (rule == null)
            {
                rule = new AttendanceRuleConfig { ClassRoomId = dto.ClassId };
                _context.AttendanceRuleConfigs.Add(rule);
            }

            rule.ThursdayMassWeightPercent = dto.ThursdayMassWeightPercent;
            rule.SundayMassWeightPercent = dto.SundayMassWeightPercent;
            rule.ClassWeightPercent = dto.ClassWeightPercent;
            rule.LateMultiplier = dto.LateMultiplier;
            rule.PermittedAbsentMultiplier = dto.PermittedAbsentMultiplier;
            rule.MakeUpBonusRate = dto.MakeUpBonusRate;
            rule.MinAttendanceRateForSacrament = dto.MinAttendanceRateForSacrament;
            rule.UpdatedBy = User.Identity?.Name ?? "GLV Chủ nhiệm";
            rule.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return Json(new { success = true, message = "Đã lưu quy ước tính điểm chuyên cần cho lớp thành công!" });
        }

    
        /// <summary>
        /// XUẤT BẢNG TỔNG HỢP ĐIỂM DANH THEO THÁNG RA EXCEL (.XLSX)
        /// </summary>
        /// <param name="classId"></param>
        /// <param name="month"></param>
        /// <param name="year"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IActionResult> ExportMonthlySummaryExcel(int classId, int? month, int? year)
        {
            var targetClass = await _context.Classes
                .AsNoTracking()
                .Where(c => c.Id == classId)
                .Select(c => new
                {
                    c.Id,
                    c.Name,
                    c.GradeLevel,
                    AcademicYearName = c.AcademicYear.Name
                })
                .FirstOrDefaultAsync();

            if (targetClass == null) return NotFound("Không tìm thấy thông tin lớp học");

            // SEC-APP-01: Áp dụng kiểm tra quyền đồng nhất cho Leadership, BranchHead (fail-closed), Teacher (AcademicYearId), ProbationaryTeacher (loại Ca Chiều)
            if (!await CanAccessClassAsync(classId))
            {
                return Forbid();
            }

            var vnToday = VietnamTimeHelper.Today;
            var targetMonth = month.HasValue && month.Value >= 1 && month.Value <= 12 ? month.Value : vnToday.Month;
            var targetYear = year.HasValue && year.Value >= 2000 && year.Value <= 2100 ? year.Value : vnToday.Year;
            var daysInMonth = DateTime.DaysInMonth(targetYear, targetMonth);

            // 1. Xác định danh sách ngày T5 và CN trong tháng
            var sessionDates = new List<(DateTime Date, DayOfWeek DayOfWeek)>();
            for (int day = 1; day <= daysInMonth; day++)
            {
                var dt = new DateTime(targetYear, targetMonth, day);
                if (dt.DayOfWeek == DayOfWeek.Thursday || dt.DayOfWeek == DayOfWeek.Sunday)
                {
                    sessionDates.Add((dt, dt.DayOfWeek));
                }
            }

            // 2. Lấy danh sách học sinh và điểm danh trong tháng (AsNoTracking + Projection gọn)
            var enrollments = await _context.Enrollments
                .AsNoTracking()
                .Where(e => e.ClassRoomId == classId && e.Student.IsActive)
                .OrderBy(e => e.Student.StudentCode).ThenBy(e => e.Student.LastName)
                .Select(e => new
                {
                    e.Id,
                    e.Student.StudentCode,
                    e.Student.ChristianName,
                    e.Student.FirstName,
                    e.Student.LastName
                })
                .ToListAsync();

            var enrollmentIds = enrollments.Select(e => e.Id).ToList();
            var startDate = VietnamTimeHelper.NormalizeBusinessDateUtcKind(new DateTime(targetYear, targetMonth, 1));
            var endDate = VietnamTimeHelper.NormalizeBusinessDateUtcKind(new DateTime(targetYear, targetMonth, daysInMonth));

            var attendances = await _context.Attendances
                .AsNoTracking()
                .Where(a => enrollmentIds.Contains(a.EnrollmentId) &&
                            a.AttendanceDate >= startDate && a.AttendanceDate <= endDate)
                .Select(a => new
                {
                    a.EnrollmentId,
                    a.AttendanceDate,
                    a.MassStatus,
                    a.ClassStatus
                })
                .ToListAsync();

            var attendancesByEnrollment = attendances.ToLookup(a => a.EnrollmentId);

            using var workbook = new XLWorkbook();
            var worksheet = workbook.Worksheets.Add($"Thang_{targetMonth}_{targetYear}");

            // 3. Tiêu đề chính
            worksheet.Cell("A1").Value = $"BẢNG TỔNG HỢP ĐIỂM DANH CHUYÊN CẦN - THÁNG {targetMonth}/{targetYear}";
            worksheet.Cell("A1").Style.Font.Bold = true;
            worksheet.Cell("A1").Style.Font.FontSize = 14;

            worksheet.Cell("A2").Value = $"Lớp: {targetClass.Name} ({targetClass.GradeLevel}) | Niên khóa: {targetClass.AcademicYearName} | Sĩ số: {enrollments.Count} em";
            worksheet.Cell("A2").Style.Font.Italic = true;

            // 4. Dựng Header 2 tầng
            int hRow1 = 4;
            int hRow2 = 5;

            worksheet.Cell(hRow1, 1).Value = "STT";
            worksheet.Range(hRow1, 1, hRow2, 1).Merge();

            worksheet.Cell(hRow1, 2).Value = "Mã QR";
            worksheet.Range(hRow1, 2, hRow2, 2).Merge();

            worksheet.Cell(hRow1, 3).Value = "Tên Thánh, Họ và Tên";
            worksheet.Range(hRow1, 3, hRow2, 3).Merge();

            int col = 4;
            foreach (var sess in sessionDates)
            {
                if (sess.DayOfWeek == DayOfWeek.Sunday)
                {
                    // CN: 2 cột (Lễ & Học)
                    worksheet.Cell(hRow1, col).Value = $"CN {sess.Date:dd/MM}";
                    worksheet.Range(hRow1, col, hRow1, col + 1).Merge().Style.Fill.BackgroundColor = XLColor.FromArgb(224, 231, 255);

                    worksheet.Cell(hRow2, col).Value = "Lễ";
                    worksheet.Cell(hRow2, col + 1).Value = "Học";
                    col += 2;
                }
                else
                {
                    // T5: 1 cột (Lễ)
                    worksheet.Cell(hRow1, col).Value = $"T5 {sess.Date:dd/MM}";
                    worksheet.Range(hRow1, col, hRow2, col).Merge().Style.Fill.BackgroundColor = XLColor.FromArgb(254, 243, 199);
                    col += 1;
                }
            }

            // Cột tổng kết Lễ
            int massSummaryStart = col;
            worksheet.Cell(hRow1, col).Value = "TỔNG LỄ";
            worksheet.Range(hRow1, col, hRow1, col + 2).Merge().Style.Fill.BackgroundColor = XLColor.FromArgb(220, 252, 231);
            worksheet.Cell(hRow2, col).Value = "Đ";
            worksheet.Cell(hRow2, col + 1).Value = "T";
            worksheet.Cell(hRow2, col + 2).Value = "V";
            col += 3;

            // Cột tổng kết Học
            int classSummaryStart = col;
            worksheet.Cell(hRow1, col).Value = "TỔNG HỌC";
            worksheet.Range(hRow1, col, hRow1, col + 2).Merge().Style.Fill.BackgroundColor = XLColor.FromArgb(219, 234, 254);
            worksheet.Cell(hRow2, col).Value = "Đ";
            worksheet.Cell(hRow2, col + 1).Value = "T";
            worksheet.Cell(hRow2, col + 2).Value = "V";

            int totalCols = col + 2;
            worksheet.Range(1, 1, 1, totalCols).Merge().Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            worksheet.Range(2, 1, 2, totalCols).Merge().Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            // Đóng khung Header
            var headerRange = worksheet.Range(hRow1, 1, hRow2, totalCols);
            headerRange.Style.Font.Bold = true;
            headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            headerRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            headerRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;

            // 5. Đổ dữ liệu học sinh
            int currRow = 6;
            int stt = 1;

            foreach (var en in enrollments)
            {
                var attByDate = attendancesByEnrollment[en.Id]
                    .GroupBy(a => a.AttendanceDate.Date)
                    .ToDictionary(g => g.Key, g => g.First());

                worksheet.Cell(currRow, 1).Value = stt++;
                worksheet.Cell(currRow, 2).Value = en.StudentCode;
                worksheet.Cell(currRow, 3).Value = $"{en.ChristianName} {en.FirstName} {en.LastName}".Trim();

                int dataCol = 4;
                int mPresent = 0, mLate = 0, mAbsent = 0;
                int cPresent = 0, cLate = 0, cAbsent = 0;

                foreach (var sess in sessionDates)
                {
                    attByDate.TryGetValue(sess.Date.Date, out var att);

                    // Xử lý cột Lễ (T5 hoặc CN)
                    string mCode = GetStatusCode(att?.MassStatus);
                    worksheet.Cell(currRow, dataCol).Value = mCode;
                    FormatStatusCell(worksheet.Cell(currRow, dataCol), mCode);

                    if (mCode == "✔" || mCode == "XH") mPresent++;
                    else if (mCode == "T") { mPresent++; mLate++; }
                    else mAbsent++;

                    dataCol++;

                    // Xử lý cột Học (Chỉ CN)
                    if (sess.DayOfWeek == DayOfWeek.Sunday)
                    {
                        string cCode = GetStatusCode(att?.ClassStatus);
                        worksheet.Cell(currRow, dataCol).Value = cCode;
                        FormatStatusCell(worksheet.Cell(currRow, dataCol), cCode);

                        if (cCode == "✔") cPresent++;
                        else if (cCode == "T") { cPresent++; cLate++; }
                        else cAbsent++;

                        dataCol++;
                    }
                }

                // Điền tổng Lễ
                worksheet.Cell(currRow, massSummaryStart).Value = mPresent;
                worksheet.Cell(currRow, massSummaryStart + 1).Value = mLate;
                worksheet.Cell(currRow, massSummaryStart + 2).Value = mAbsent;

                // Điền tổng Học
                worksheet.Cell(currRow, classSummaryStart).Value = cPresent;
                worksheet.Cell(currRow, classSummaryStart + 1).Value = cLate;
                worksheet.Cell(currRow, classSummaryStart + 2).Value = cAbsent;

                // Canh lề và viền từng ô
                for (int c = 1; c <= totalCols; c++)
                {
                    worksheet.Cell(currRow, c).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    if (c != 3) worksheet.Cell(currRow, c).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                }

                currRow++;
            }

            worksheet.Columns().AdjustToContents();

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            var content = stream.ToArray();
            var fileName = $"DiemDanh_Thang{targetMonth}_{targetYear}_{targetClass.Name.Replace(" ", "_")}.xlsx";

            return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }

        // Hàm chuyển trạng thái thành ký hiệu viết tắt
        private static string GetStatusCode(string? status)
        {
            return status switch
            {
                "LINED_UP" => "XH",
                "PRESENT" => "✔",
                "LATE" => "T",
                "ABSENT_PERMITTED" => "P",
                _ => "K"
            };
        }

        // Định dạng màu sắc ô Excel theo trạng thái
        private static void FormatStatusCell(IXLCell cell, string code)
        {
            switch (code)
            {
                case "XH":
                    cell.Style.Font.FontColor = XLColor.FromArgb(126, 34, 206);
                    cell.Style.Font.Bold = true;
                    break;
                case "✔":
                    cell.Style.Font.FontColor = XLColor.FromArgb(21, 128, 61);
                    cell.Style.Font.Bold = true;
                    break;
                case "T":
                    cell.Style.Font.FontColor = XLColor.FromArgb(161, 98, 7);
                    cell.Style.Font.Bold = true;
                    break;
                case "P":
                    cell.Style.Font.FontColor = XLColor.FromArgb(3, 105, 161);
                    break;
                case "K":
                    cell.Style.Font.FontColor = XLColor.FromArgb(185, 28, 28);
                    cell.Style.Font.Bold = true;
                    break;
            }
        }

        #endregion

        #region Offline-First Attendance APIs (FEAT-P3-06)
        /// <summary>
        /// 1. GET: /Attendance/GetOfflineStudentsCache?classId=... (TASK-P3-06.1 / TASK-INF-08)
        /// Tải danh sách thiếu nhi trong niên khóa hiện hành (đệm trên Redis 5 phút, lọc theo phạm vi quyền của GLV) để lưu vào IndexedDB
        /// </summary>
        [HttpGet]
        [EnableRateLimiting(SecurityExtensions.PolicyQrAttendance)]
        public async Task<IActionResult> GetOfflineStudentsCache(int? classId)
        {
            var currentYear = await GetCurrentAcademicYearAsync();

            if (currentYear == null)
            {
                return Json(new { success = false, message = "Chưa có niên khóa nào được kích hoạt." });
            }

            // P2-SEC-02 FIX: Lấy danh sách ID các lớp được phép truy cập của User hiện tại (Leadership / BranchHead / Teacher)
            var authorizedClasses = await GetAuthorizedClassesAsync(currentYear.Id);
            var authorizedClassIds = authorizedClasses.Select(c => c.Id).ToHashSet();

            if (!authorizedClassIds.Any())
            {
                return Json(new
                {
                    success = true,
                    academicYear = currentYear.Name,
                    cachedAtUtc = DateTime.UtcNow,
                    totalCount = 0,
                    students = new List<OfflineStudentCacheItemDto>()
                });
            }

            if (classId.HasValue && classId.Value > 0 && !authorizedClassIds.Contains(classId.Value))
            {
                return Forbid();
            }

            // TASK-INF-08: Đệm danh sách toàn bộ thiếu nhi hiện hành + mã năm cũ trên Redis 5 phút để 20-30 máy GLV mở /Attendance/ScanQr đồng thời không đánh sập DB
            var allYearStudents = await _cache.GetOrSetAsync(
                RedisAttendanceKeys.OfflineStudentsCache(currentYear.Id),
                async () =>
                {
                    var list = await _context.Enrollments
                        .AsNoTracking()
                        .Where(e => e.ClassRoom.AcademicYearId == currentYear.Id && e.Student.IsActive)
                        .OrderBy(e => e.ClassRoom.Name)
                        .ThenBy(e => e.Student.StudentCode)
                        .Select(e => new OfflineStudentCacheItemDto
                        {
                            EnrollmentId = e.Id,
                            StudentId = e.StudentId,
                            StudentCode = e.Student.StudentCode.ToUpper(),
                            ChristianName = e.Student.ChristianName,
                            FullName = (e.Student.FirstName + " " + e.Student.LastName).Trim(),
                            Gender = e.Student.Gender ?? "Nam",
                            ClassId = e.ClassRoomId,
                            ClassName = e.ClassRoom.Name,
                            GradeLevel = e.ClassRoom.GradeLevel
                        })
                        .ToListAsync();

                    if (list.Count > 0)
                    {
                        var studentIds = list.Select(s => s.StudentId).Distinct().ToList();
                        var historyCodes = await _context.StudentCodeHistories
                            .AsNoTracking()
                            .Where(h => studentIds.Contains(h.StudentId))
                            .Select(h => new { h.StudentId, h.OriginalCode, h.ArchivedYearCode })
                            .ToListAsync();

                        var historyMap = historyCodes
                            .GroupBy(h => h.StudentId)
                            .ToDictionary(
                                g => g.Key,
                                g => g.Select(h => (h.OriginalCode ?? string.Empty).Trim().ToUpperInvariant())
                                      .Concat(g.Select(h => (h.ArchivedYearCode ?? string.Empty).Trim().ToUpperInvariant()))
                                      .Where(c => !string.IsNullOrEmpty(c))
                                      .Distinct()
                                      .ToList()
                            );

                        foreach (var stu in list)
                        {
                            if (historyMap.TryGetValue(stu.StudentId, out var oldCodes))
                            {
                                stu.HistoricalCodes = oldCodes;
                            }
                        }
                    }

                    return list;
                },
                OfflineStudentsCacheTtl);

            var students = allYearStudents
                .Where(s => authorizedClassIds.Contains(s.ClassId) &&
                            (!classId.HasValue || classId.Value <= 0 || s.ClassId == classId.Value))
                .ToList();

            return Json(new
            {
                success = true,
                academicYear = currentYear.Name,
                cachedAtUtc = DateTime.UtcNow,
                totalCount = students.Count,
                students
            });
        }

        /// <summary>
        /// 2. POST: /Attendance/SyncOfflineQueue (TASK-P3-06.4 & TASK-P3-06.5 / TASK-INF-08)
        /// Đồng bộ hàng đợi điểm danh Offline từ IndexedDB lên Server kèm xử lý xung đột (Conflict Resolution)
        /// </summary>
        private static readonly TimeSpan OfflineIdempotencyTtl = TimeSpan.FromHours(24);
        private static string GetOfflineIdempotencyKey(string clientRecordId) => $"ATT:OFFLINE:IDEMP:{clientRecordId.Trim()}";

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting(SecurityExtensions.PolicyQrAttendance)]
        public async Task<IActionResult> SyncOfflineQueue([FromBody] OfflineSyncQueueRequestDto request)
        {
            if (request == null || request.Records == null || !request.Records.Any())
            {
                return Json(new { success = true, syncedCount = 0, syncedClientIds = new List<string>(), message = "Không có dữ liệu chờ đồng bộ." });
            }

            var currentYear = await GetCurrentAcademicYearAsync();
            if (currentYear == null)
            {
                return BadRequest(new { success = false, message = "Chưa kích hoạt niên khóa hiện hành." });
            }

            // SEC-APP-01: Kiểm tra phạm vi quyền hạn theo khối (fail-closed nếu BranchHead chưa có ManagedGradeLevel)
            string? managedGrade = null;
            if (!IsLeadership && User.IsInRole(UserRole.BranchHead))
            {
                managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;
                if (string.IsNullOrWhiteSpace(managedGrade))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        success = false,
                        message = "Tài khoản Trưởng khối chưa được phân công Khối phụ trách."
                    });
                }
            }

            // P2-SEC-02 FIX: Lấy tập hợp các lớp mà người dùng hiện tại có thẩm quyền đồng bộ điểm danh
            var authorizedClasses = await GetAuthorizedClassesAsync(currentYear.Id);
            var authorizedClassIds = authorizedClasses.Select(c => c.Id).ToHashSet();
            if (!authorizedClassIds.Any())
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    message = "Bạn không có quyền đồng bộ điểm danh cho lớp nào trong niên khóa hiện hành."
                });
            }

            var linkedStudentId = await StaffSelfActionGuard.GetLinkedStudentIdAsync(_context, _cache, CurrentUserId);

            var enrollmentIds = request.Records
                .Where(r => r.EnrollmentId > 0)
                .Select(r => r.EnrollmentId)
                .Distinct()
                .ToList();

            var studentCodes = request.Records
                .Where(r => r.EnrollmentId <= 0 && !string.IsNullOrWhiteSpace(r.StudentCode))
                .Select(r => r.StudentCode.Trim().ToUpperInvariant())
                .Distinct()
                .ToList();

            // Projection gọn + AsNoTracking thay vì Include toàn bộ Student & ClassRoom
            var validEnrollments = await _context.Enrollments
                .AsNoTracking()
                .Where(e => e.ClassRoom.AcademicYearId == currentYear.Id &&
                            (enrollmentIds.Contains(e.Id) || studentCodes.Contains(e.Student.StudentCode.ToUpper())))
                .Select(e => new OfflineSyncEnrollmentProjection
                {
                    Id = e.Id,
                    StudentId = e.StudentId,
                    ClassRoomId = e.ClassRoomId,
                    StudentCode = e.Student.StudentCode,
                    GradeLevel = e.ClassRoom.GradeLevel,
                    Session = e.ClassRoom.Session
                })
                .ToListAsync();

            var enrollmentById = validEnrollments.ToDictionary(e => e.Id, e => e);
            var enrollmentByCode = validEnrollments
                .GroupBy(e => e.StudentCode.ToUpperInvariant())
                .ToDictionary(g => g.Key, g => g.First());

            var alreadyIdempotentClientIds = new List<string>();
            var skippedRecords = new List<object>();
            var seenBatchClientIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var itemsToProcess = new List<(OfflineSyncItemDto Item, OfflineSyncEnrollmentProjection Enrollment, DateTime ClientTsUtc, DateTime ClientVnTime, DateTime AttDateUtc)>();
            var candidatePartitions = new HashSet<(int ClassId, DateTime DateUtc)>();

            var candidateIdempKeys = request.Records
                .Select(r => r.ClientRecordId?.Trim())
                .Where(cid => !string.IsNullOrEmpty(cid))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(cid => GetOfflineIdempotencyKey(cid!))
                .ToList();

            var existingIdempMap = candidateIdempKeys.Count > 0
                ? await _cache.GetManyAsync<string>(candidateIdempKeys)
                : new Dictionary<string, string?>(StringComparer.Ordinal);

            foreach (var item in request.Records.OrderBy(r => NormalizeClientTimestampUtc(r.ClientTimestampUtc)))
            {
                var clientRecordId = (item.ClientRecordId ?? string.Empty).Trim();

                OfflineSyncEnrollmentProjection? targetEnrollment = null;
                if (item.EnrollmentId > 0 && enrollmentById.TryGetValue(item.EnrollmentId, out var enrById))
                {
                    targetEnrollment = enrById;
                }
                else if (!string.IsNullOrWhiteSpace(item.StudentCode) &&
                         enrollmentByCode.TryGetValue(item.StudentCode.Trim().ToUpperInvariant(), out var enrByCode))
                {
                    targetEnrollment = enrByCode;
                }

                if (targetEnrollment == null)
                {
                    skippedRecords.Add(new { clientRecordId, reason = "Không tìm thấy hồ sơ xếp lớp hợp lệ." });
                    continue;
                }

                // SEC-APP-01: Chặn ghi đè điểm danh chéo lớp / khối / Ca Chiều (ProbationaryTeacher)
                if (!authorizedClassIds.Contains(targetEnrollment.ClassRoomId) ||
                    (!string.IsNullOrWhiteSpace(managedGrade) &&
                     !string.Equals(targetEnrollment.GradeLevel.Trim(), managedGrade.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                    (User.IsInRole(UserRole.ProbationaryTeacher) &&
                     GradeLevel.IsAfternoonSession(targetEnrollment.Session, targetEnrollment.GradeLevel)))
                {
                    skippedRecords.Add(new { clientRecordId, reason = "Bạn không có quyền đồng bộ điểm danh cho lớp/khối này." });
                    continue;
                }

                // SEC-APP-02: Chặn tự điểm danh cho chính mình trong hàng đợi Offline
                if (StaffSelfActionGuard.IsSelfStudentAction(linkedStudentId, targetEnrollment.StudentId))
                {
                    _logger.LogWarning(
                        "SECURITY SELF_SYNC_BLOCKED: UserId={UserId} attempted offline sync for self StudentId={StudentId}, ClientRecordId={ClientRecordId}",
                        CurrentUserId, targetEnrollment.StudentId, clientRecordId);
                    skippedRecords.Add(new { clientRecordId, reason = "Không thể tự điểm danh cho chính hồ sơ thiếu nhi của mình." });
                    continue;
                }

                // LOG-CON-01: Deduplicate repeated ClientRecordId qua cache (TTL 24h) + trong cùng lô
                if (!string.IsNullOrEmpty(clientRecordId))
                {
                    if (!seenBatchClientIds.Add(clientRecordId))
                    {
                        alreadyIdempotentClientIds.Add(clientRecordId);
                        continue;
                    }

                    if (existingIdempMap.TryGetValue(GetOfflineIdempotencyKey(clientRecordId), out var idempVal) &&
                        !string.IsNullOrEmpty(idempVal))
                    {
                        alreadyIdempotentClientIds.Add(clientRecordId);
                        continue;
                    }
                }

                var clientTsUtc = NormalizeClientTimestampUtc(item.ClientTimestampUtc);
                var clientVnTime = VietnamTimeHelper.ToVietnamTime(clientTsUtc);
                var attDateUtc = NormalizeOfflineBusinessDateUtc(item.AttendanceDate, clientVnTime);

                itemsToProcess.Add((item, targetEnrollment, clientTsUtc, clientVnTime, attDateUtc));
                candidatePartitions.Add((targetEnrollment.ClassRoomId, attDateUtc));
            }

            if (itemsToProcess.Count == 0)
            {
                var idempOnlyIds = alreadyIdempotentClientIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return Json(new
                {
                    success = true,
                    syncedCount = 0,
                    syncedClientIds = idempOnlyIds,
                    skippedCount = skippedRecords.Count,
                    skippedRecords,
                    message = skippedRecords.Count > 0 && idempOnlyIds.Count == 0
                        ? "Không có bản ghi hợp lệ để đồng bộ (một số mục bị từ chối do phân quyền)."
                        : "Dữ liệu điểm danh ngoại tuyến đã được đồng bộ trước đó."
                });
            }

            var newlySyncedClientIds = new List<string>();
            int upsertedCount = 0;
            var touchedPartitions = new HashSet<(int ClassId, DateTime DateUtc)>();
            var touchedStudentIds = new HashSet<long>();

            var strategy = _context.Database.CreateExecutionStrategy();

            try
            {
                // LOG-CON-01: Khóa tuần tự theo phân vùng trên IRedisAttendanceService để không race với FlushSingleClassByIdAsync
                await _redisAttendance.ExecuteWithPartitionsFlushLockAsync(candidatePartitions, async () =>
                {
                    await strategy.ExecuteAsync(async () =>
                    {
                        const int maxConflictRetries = 2;
                        for (int attempt = 0; attempt <= maxConflictRetries; attempt++)
                        {
                            _context.ChangeTracker.Clear();
                            newlySyncedClientIds.Clear();
                            upsertedCount = 0;
                            touchedPartitions.Clear();
                            touchedStudentIds.Clear();

                            await using var transaction = await _context.Database.BeginTransactionAsync();
                            try
                            {
                                var targetDates = itemsToProcess.Select(x => x.AttDateUtc).Distinct().ToList();
                                var targetEnrIds = itemsToProcess.Select(x => x.Enrollment.Id).Distinct().ToList();

                                var existingAttendances = await _context.Attendances
                                    .Where(a => targetEnrIds.Contains(a.EnrollmentId) && targetDates.Contains(a.AttendanceDate))
                                    .ToListAsync();

                                var attendanceMap = existingAttendances
                                    .ToDictionary(a => (a.EnrollmentId, a.AttendanceDate.Date), a => a);

                                var pendingOfflineAudits = new List<(
                                    Attendance Record,
                                    string RecordType,
                                    bool IsNew,
                                    bool OldMassAtt,
                                    string OldMassSt,
                                    bool NewMassAtt,
                                    string NewMassSt,
                                    bool OldClassAtt,
                                    string OldClassSt,
                                    bool NewClassAtt,
                                    string NewClassSt,
                                    string? OldNote,
                                    string? NewNote)>();

                                foreach (var (item, targetEnrollment, clientTsUtc, clientVnTime, attDate) in itemsToProcess)
                                {
                                    var normalizedType = string.Equals(item.RecordType?.Trim(), "QR_SCAN", StringComparison.OrdinalIgnoreCase)
                                        ? "QR_SCAN"
                                        : "BATCH_ROW";

                                    bool effectiveMassAtt;
                                    string effectiveMassSt;
                                    TimeSpan? incomingMassTime;
                                    bool effectiveClassAtt;
                                    string effectiveClassSt;
                                    TimeSpan? incomingClassTime;

                                    if (normalizedType == "QR_SCAN")
                                    {
                                        (effectiveMassAtt, effectiveMassSt, incomingMassTime,
                                         effectiveClassAtt, effectiveClassSt, incomingClassTime) =
                                            EvaluateServerSideOfflineQrStatus(item, targetEnrollment.GradeLevel, clientVnTime);
                                    }
                                    else
                                    {
                                        effectiveMassAtt = item.AttendedMass;
                                        effectiveMassSt = RedisAttendanceService.NormalizeAttendanceStatus(item.AttendedMass, item.MassStatus, allowLinedUp: true);
                                        incomingMassTime = null;

                                        effectiveClassAtt = item.ClassAttended;
                                        effectiveClassSt = RedisAttendanceService.NormalizeAttendanceStatus(item.ClassAttended, item.ClassStatus, allowLinedUp: false);
                                        incomingClassTime = null;
                                    }

                                    var trimmedNote = string.IsNullOrWhiteSpace(item.Note) ? null : item.Note.Trim();
                                    if (trimmedNote != null && trimmedNote.Length > 500)
                                    {
                                        trimmedNote = trimmedNote[..500];
                                    }

                                    bool isNewRecord = false;
                                    bool oldMassAtt = false;
                                    string oldMassSt = AttendanceStatus.AbsentUnpermitted;
                                    bool oldClassAtt = false;
                                    string oldClassSt = AttendanceStatus.AbsentUnpermitted;
                                    string? oldNote = null;

                                    if (!attendanceMap.TryGetValue((targetEnrollment.Id, attDate.Date), out var existing))
                                    {
                                        isNewRecord = true;
                                        existing = new Attendance
                                        {
                                            EnrollmentId = targetEnrollment.Id,
                                            AttendanceDate = attDate,
                                            DayOfWeek = attDate.DayOfWeek,
                                            AttendedMass = effectiveMassAtt,
                                            MassStatus = effectiveMassSt,
                                            MassCheckInTime = incomingMassTime,
                                            ClassAttended = effectiveClassAtt,
                                            ClassStatus = effectiveClassSt,
                                            ClassCheckInTime = incomingClassTime,
                                            Note = trimmedNote,
                                            CreatedAt = DateTime.UtcNow
                                        };
                                        _context.Attendances.Add(existing);
                                        attendanceMap[(targetEnrollment.Id, attDate.Date)] = existing;
                                    }
                                    else
                                    {
                                        oldMassAtt = existing.AttendedMass;
                                        oldMassSt = existing.MassStatus;
                                        oldClassAtt = existing.ClassAttended;
                                        oldClassSt = existing.ClassStatus;
                                        oldNote = existing.Note;

                                        var existingCreatedUtc = existing.CreatedAt.Kind == DateTimeKind.Unspecified
                                            ? DateTime.SpecifyKind(existing.CreatedAt, DateTimeKind.Utc)
                                            : existing.CreatedAt.ToUniversalTime();

                                        bool massProtectedByNewerPermitted =
                                            string.Equals(existing.MassStatus, AttendanceStatus.AbsentPermitted, StringComparison.OrdinalIgnoreCase) &&
                                            existingCreatedUtc > clientTsUtc;

                                        bool classProtectedByNewerPermitted =
                                            string.Equals(existing.ClassStatus, AttendanceStatus.AbsentPermitted, StringComparison.OrdinalIgnoreCase) &&
                                            existingCreatedUtc > clientTsUtc;

                                        if (normalizedType == "QR_SCAN")
                                        {
                                            if (effectiveMassAtt && !massProtectedByNewerPermitted)
                                            {
                                                if (!existing.AttendedMass)
                                                {
                                                    existing.AttendedMass = true;
                                                    existing.MassStatus = effectiveMassSt;
                                                    existing.MassCheckInTime = incomingMassTime;
                                                }
                                                else
                                                {
                                                    if (incomingMassTime.HasValue &&
                                                        (!existing.MassCheckInTime.HasValue || incomingMassTime.Value < existing.MassCheckInTime.Value))
                                                    {
                                                        existing.MassCheckInTime = incomingMassTime;
                                                    }
                                                    existing.MassStatus = PickBetterAttendanceStatus(existing.MassStatus, effectiveMassSt);
                                                }
                                            }

                                            if (effectiveClassAtt && !classProtectedByNewerPermitted)
                                            {
                                                if (!existing.ClassAttended)
                                                {
                                                    existing.ClassAttended = true;
                                                    existing.ClassStatus = effectiveClassSt;
                                                    existing.ClassCheckInTime = incomingClassTime;
                                                }
                                                else
                                                {
                                                    if (incomingClassTime.HasValue &&
                                                        (!existing.ClassCheckInTime.HasValue || incomingClassTime.Value < existing.ClassCheckInTime.Value))
                                                    {
                                                        existing.ClassCheckInTime = incomingClassTime;
                                                    }
                                                    existing.ClassStatus = PickBetterAttendanceStatus(existing.ClassStatus, effectiveClassSt);
                                                }
                                            }
                                        }
                                        else
                                        {
                                            // Bản ghi từ Sổ Điểm Danh Lớp (BATCH_ROW):
                                            // 1. Không ghi đè ABSENT_PERMITTED nếu quyết định phép mới hơn timestamp offline
                                            // 2. Bảo toàn lượt quét QR nếu bản lưu sổ lớp chưa có mặt
                                            // 3. Không bao giờ để BATCH_ROW hạ bậc LINED_UP / PRESENT xuống LATE
                                            bool preserveQrMass = existing.AttendedMass && existing.MassCheckInTime.HasValue && !effectiveMassAtt;
                                            bool preventMassDowngrade =
                                                (string.Equals(existing.MassStatus, AttendanceStatus.LinedUp, StringComparison.OrdinalIgnoreCase) ||
                                                 string.Equals(existing.MassStatus, AttendanceStatus.Present, StringComparison.OrdinalIgnoreCase)) &&
                                                string.Equals(effectiveMassSt, AttendanceStatus.Late, StringComparison.OrdinalIgnoreCase);

                                            if (!massProtectedByNewerPermitted && !preserveQrMass && !preventMassDowngrade)
                                            {
                                                existing.AttendedMass = effectiveMassAtt;
                                                existing.MassStatus = effectiveMassSt;
                                                if (!effectiveMassAtt)
                                                {
                                                    existing.MassCheckInTime = null;
                                                }
                                            }

                                            bool preserveQrClass = existing.ClassAttended && existing.ClassCheckInTime.HasValue && !effectiveClassAtt;
                                            bool preventClassDowngrade =
                                                (string.Equals(existing.ClassStatus, AttendanceStatus.Present, StringComparison.OrdinalIgnoreCase) ||
                                                 string.Equals(existing.ClassStatus, AttendanceStatus.LinedUp, StringComparison.OrdinalIgnoreCase)) &&
                                                string.Equals(effectiveClassSt, AttendanceStatus.Late, StringComparison.OrdinalIgnoreCase);

                                            if (!classProtectedByNewerPermitted && !preserveQrClass && !preventClassDowngrade)
                                            {
                                                existing.ClassAttended = effectiveClassAtt;
                                                existing.ClassStatus = effectiveClassSt;
                                                if (!effectiveClassAtt)
                                                {
                                                    existing.ClassCheckInTime = null;
                                                }
                                            }

                                            if (!string.IsNullOrWhiteSpace(trimmedNote))
                                            {
                                                existing.Note = trimmedNote;
                                            }
                                        }
                                    }

                                    bool changed = isNewRecord
                                        ? (existing.AttendedMass ||
                                           existing.MassStatus != AttendanceStatus.AbsentUnpermitted ||
                                           existing.ClassAttended ||
                                           existing.ClassStatus != AttendanceStatus.AbsentUnpermitted ||
                                           !string.IsNullOrWhiteSpace(existing.Note))
                                        : RedisAttendanceService.HasAttendanceStateChanged(
                                            oldMassAtt, oldMassSt, existing.AttendedMass, existing.MassStatus,
                                            oldClassAtt, oldClassSt, existing.ClassAttended, existing.ClassStatus,
                                            oldNote, existing.Note);

                                    if (changed)
                                    {
                                        pendingOfflineAudits.Add((
                                            existing,
                                            normalizedType,
                                            isNewRecord,
                                            oldMassAtt,
                                            oldMassSt,
                                            existing.AttendedMass,
                                            existing.MassStatus,
                                            oldClassAtt,
                                            oldClassSt,
                                            existing.ClassAttended,
                                            existing.ClassStatus,
                                            oldNote,
                                            existing.Note));
                                    }

                                    var cid = (item.ClientRecordId ?? string.Empty).Trim();
                                    if (!string.IsNullOrEmpty(cid))
                                    {
                                        newlySyncedClientIds.Add(cid);
                                    }
                                    upsertedCount++;
                                    touchedPartitions.Add((targetEnrollment.ClassRoomId, attDate));
                                    touchedStudentIds.Add(targetEnrollment.StudentId);
                                }

                                await _context.SaveChangesAsync();

                                if (pendingOfflineAudits.Any())
                                {
                                    var operatorName = RedisAttendanceService.SafeTruncate(CurrentOperatorName, 100) ?? "GLV";
                                    var clientIp = RedisAttendanceService.SafeTruncate(CurrentClientIp, 45);

                                    var offlineAuditLogs = pendingOfflineAudits.Select(p =>
                                    {
                                        var actionType = p.RecordType == "QR_SCAN" ? "OFFLINE_QR_SYNC" : "OFFLINE_BATCH_SYNC";
                                        var prefix = p.RecordType == "QR_SCAN" ? "Đồng bộ QR Offline" : "Đồng bộ Sổ lớp Offline";
                                        return new AttendanceAuditLog
                                        {
                                            AttendanceId = p.Record.Id,
                                            ActionType = actionType,
                                            OldValues = RedisAttendanceService.FormatStateSnapshot(p.OldMassAtt, p.OldMassSt, p.OldClassAtt, p.OldClassSt, p.OldNote, isNewRecord: p.IsNew),
                                            NewValues = RedisAttendanceService.FormatStateSnapshot(p.NewMassAtt, p.NewMassSt, p.NewClassAtt, p.NewClassSt, p.NewNote),
                                            ModifiedBy = operatorName,
                                            Reason = RedisAttendanceService.BuildAuditReasonSummary(
                                                prefix, p.IsNew,
                                                p.OldMassAtt, p.OldMassSt, p.NewMassAtt, p.NewMassSt,
                                                p.OldClassAtt, p.OldClassSt, p.NewClassAtt, p.NewClassSt,
                                                p.OldNote, p.NewNote),
                                            IpAddress = clientIp,
                                            CreatedAt = DateTime.UtcNow
                                        };
                                    }).ToList();

                                    await _context.AttendanceAuditLogs.AddRangeAsync(offlineAuditLogs);
                                    await _context.SaveChangesAsync();
                                }

                                await transaction.CommitAsync();
                                break;
                            }
                            catch (DbUpdateException dbEx) when (IsPostgresUniqueViolation(dbEx) && attempt < maxConflictRetries)
                            {
                                await transaction.RollbackAsync();
                                _context.ChangeTracker.Clear();
                                _logger.LogWarning(
                                    dbEx,
                                    "Phát hiện xung đột khóa duy nhất (23505) khi đồng bộ offline (lần {Attempt}), tải lại bản ghi hiện hành và hợp nhất lại.",
                                    attempt + 1);
                            }
                        }
                    });

                    await _redisAttendance.FinalizePartitionsAfterExternalSyncAsync(touchedPartitions);
                });

                // Lưu khóa idempotency 24h SAU KHI transaction PostgreSQL commit thành công
                foreach (var cid in newlySyncedClientIds.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    await _cache.SetAsync(GetOfflineIdempotencyKey(cid), "1", OfflineIdempotencyTtl);
                }

                foreach (var studentId in touchedStudentIds)
                {
                    await _cache.RemoveAsync($"staff_lookup:student_360:{studentId}");
                }

                var syncedClientIds = alreadyIdempotentClientIds
                    .Concat(newlySyncedClientIds)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                _logger.LogInformation("AUDIT OFFLINE_SYNC: User={User} synced {Count} new + {ReplayCount} idempotent offline records.",
                    User.Identity?.Name, upsertedCount, alreadyIdempotentClientIds.Count);

                return Json(new
                {
                    success = true,
                    syncedCount = upsertedCount,
                    syncedClientIds,
                    skippedCount = skippedRecords.Count,
                    skippedRecords,
                    message = $"Đã đồng bộ thành công {upsertedCount} lượt điểm danh ngoại tuyến lên máy chủ!"
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi đồng bộ dữ liệu điểm danh Offline");
                return StatusCode(500, new
                {
                    success = false,
                    message = "Đã xảy ra lỗi khi đồng bộ dữ liệu lên máy chủ. Dữ liệu vẫn được giữ an toàn trên thiết bị để thử lại."
                });
            }
        }

        private static DateTime NormalizeClientTimestampUtc(DateTime rawTimestamp)
        {
            if (rawTimestamp == default)
            {
                return DateTime.UtcNow;
            }

            return rawTimestamp.Kind switch
            {
                DateTimeKind.Utc => rawTimestamp,
                DateTimeKind.Local => rawTimestamp.ToUniversalTime(),
                _ => DateTime.SpecifyKind(rawTimestamp, DateTimeKind.Utc)
            };
        }

        private static DateTime NormalizeOfflineBusinessDateUtc(DateTime rawAttendanceDate, DateTime clientVnTime)
        {
            if (rawAttendanceDate == default)
            {
                return VietnamTimeHelper.NormalizeBusinessDateUtcKind(clientVnTime);
            }

            if (rawAttendanceDate.Kind == DateTimeKind.Utc && rawAttendanceDate.TimeOfDay != TimeSpan.Zero)
            {
                return VietnamTimeHelper.NormalizeBusinessDateUtcKind(VietnamTimeHelper.ToVietnamTime(rawAttendanceDate));
            }

            return VietnamTimeHelper.NormalizeBusinessDateUtcKind(rawAttendanceDate);
        }

        private static (
            bool MassAtt,
            string MassStatus,
            TimeSpan? MassTime,
            bool ClassAtt,
            string ClassStatus,
            TimeSpan? ClassTime) EvaluateServerSideOfflineQrStatus(
                OfflineSyncItemDto item,
                string gradeLevel,
                DateTime clientVnTime)
        {
            var mode = (item.SessionMode ?? string.Empty).Trim().ToUpperInvariant();
            var timeOfDay = clientVnTime.TimeOfDay;

            if (mode == "SUNDAY_MASS" || mode == "THURSDAY_MASS" || mode == "CATECHISM_CLASS" || mode == "CAMPAIGN_MONTH")
            {
                var (isMass, isClass, status, _) = RedisAttendanceService.EvaluateSessionCheckIn(clientVnTime, gradeLevel, mode);
                return (
                    isMass,
                    isMass ? status : AttendanceStatus.AbsentUnpermitted,
                    isMass ? timeOfDay : null,
                    isClass,
                    isClass ? status : AttendanceStatus.AbsentUnpermitted,
                    isClass ? timeOfDay : null);
            }

            var eval = AttendanceTimeHelper.EvaluateCheckIn(clientVnTime, gradeLevel);
            if (eval.isMass || eval.isClass)
            {
                return (
                    eval.isMass,
                    eval.isMass ? eval.calculatedStatus : AttendanceStatus.AbsentUnpermitted,
                    eval.isMass ? timeOfDay : null,
                    eval.isClass,
                    eval.isClass ? eval.calculatedStatus : AttendanceStatus.AbsentUnpermitted,
                    eval.isClass ? timeOfDay : null);
            }

            // Ngoài khung giờ chuẩn (ví dụ quét thử hoặc quét bù): đánh giá theo loại buổi nhưng vẫn suy luận trạng thái từ clientVnTime
            if (item.AttendedMass)
            {
                var massStatus = clientVnTime.DayOfWeek == DayOfWeek.Sunday
                    ? (timeOfDay < new TimeSpan(6, 35, 0)
                        ? AttendanceStatus.LinedUp
                        : (timeOfDay < new TimeSpan(7, 0, 0) ? AttendanceStatus.Present : AttendanceStatus.Late))
                    : AttendanceStatus.Present;
                return (true, massStatus, timeOfDay, false, AttendanceStatus.AbsentUnpermitted, null);
            }

            bool isMorning = !GradeLevel.IsAfternoonGrade(gradeLevel);
            var classStatus = clientVnTime.DayOfWeek == DayOfWeek.Sunday
                ? ((isMorning ? timeOfDay < new TimeSpan(9, 30, 0) : timeOfDay < new TimeSpan(15, 15, 0))
                    ? AttendanceStatus.Present
                    : AttendanceStatus.Late)
                : AttendanceStatus.Present;
            return (false, AttendanceStatus.AbsentUnpermitted, null, true, classStatus, timeOfDay);
        }

        private static bool IsPostgresUniqueViolation(DbUpdateException ex) =>
            ex.InnerException is Npgsql.PostgresException pgEx && pgEx.SqlState == "23505";

        /// <summary>
        /// Ưu tiên giữ trạng thái điểm danh có lợi nhất khi 2 thiết bị cùng quét mã cho 1 học sinh
        /// </summary>
        private static string PickBetterAttendanceStatus(string currentStatus, string incomingStatus)
        {
            static int Rank(string status) => status switch
            {
                AttendanceStatus.LinedUp => 4,
                AttendanceStatus.Present => 3,
                AttendanceStatus.Late => 2,
                AttendanceStatus.AbsentPermitted => 1,
                _ => 0
            };

            return Rank(incomingStatus) > Rank(currentStatus) ? incomingStatus : currentStatus;
        }

        /// <summary>
        /// TASK-INF-08: Đọc niên khóa hiện hành từ Redis Cache (TTL 12h, tự động hủy khi đổi niên khóa tại AcademicYearsController)
        /// </summary>
        private async Task<AcademicYear?> GetCurrentAcademicYearAsync()
        {
            var cached = await _cache.GetAsync<AcademicYear>(CacheKeys.CurrentAcademicYear);
            if (cached != null && cached.IsCurrent)
            {
                return cached;
            }

            var currentYear = await _context.AcademicYears
                .AsNoTracking()
                .FirstOrDefaultAsync(y => y.IsCurrent);

            if (currentYear != null)
            {
                await _cache.SetAsync(CacheKeys.CurrentAcademicYear, currentYear, CurrentYearCacheTtl);
            }

            return currentYear;
        }

        private async Task<HashSet<int>> GetTeacherAssignedClassIdsCachedAsync(long userId, int academicYearId)
        {
            if (userId <= 0) return new HashSet<int>();

            var assignedList = await _cache.GetOrSetAsync(
                RedisAttendanceKeys.TeacherAuthorizedClassIds(userId, academicYearId),
                async () => await _context.ClassTeachers
                    .AsNoTracking()
                    .Where(ct => ct.UserId == userId &&
                                 (academicYearId == 0
                                     ? ct.AcademicYearId == ct.ClassRoom.AcademicYearId
                                     : (ct.AcademicYearId == academicYearId && ct.ClassRoom.AcademicYearId == academicYearId)))
                    .Select(ct => ct.ClassRoomId)
                    .Distinct()
                    .ToListAsync(),
                MetadataCacheTtl);

            return assignedList.ToHashSet();
        }

        /// <summary>
        /// P2-SEC-01 & P2-SEC-02 FIX / SEC-APP-01 / TASK-INF-08: Lấy danh sách lớp học mà người dùng hiện tại được phép truy cập (đệm trên Redis 2 phút)
        /// - Leadership (Admin, Cha Xứ, BĐH): Toàn bộ lớp
        /// - BranchHead (Trưởng khối): Fail-closed nếu chưa gán ManagedGradeLevel; chỉ các lớp thuộc khối phụ trách
        /// - Teacher (Giáo lý viên): Chỉ các lớp được phân công trong ClassTeachers khớp AcademicYearId
        /// - ProbationaryTeacher (GLV Dự Bị): Chỉ các lớp được phân công khớp AcademicYearId thuộc Ca Sáng (loại trừ Bao Đồng, Dự Bị)
        /// </summary>
        private async Task<List<ClassRoom>> GetAuthorizedClassesAsync(int academicYearId)
        {
            var allYearClasses = await _cache.GetOrSetAsync(
                RedisAttendanceKeys.ClassesByYear(academicYearId),
                async () => await _context.Classes
                    .AsNoTracking()
                    .Where(c => academicYearId == 0 || c.AcademicYearId == academicYearId)
                    .OrderBy(c => c.GradeLevel)
                    .ThenBy(c => c.Name)
                    .ToListAsync(),
                MetadataCacheTtl);

            if (IsLeadership)
            {
                return allYearClasses;
            }

            if (User.IsInRole(UserRole.BranchHead))
            {
                var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;
                if (string.IsNullOrWhiteSpace(managedGrade))
                {
                    return new List<ClassRoom>();
                }

                return allYearClasses
                    .Where(c => string.Equals(c.GradeLevel.Trim(), managedGrade.Trim(), StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            var uid = CurrentUserId;
            if (uid <= 0)
            {
                return new List<ClassRoom>();
            }

            if (User.IsInRole(UserRole.ProbationaryTeacher))
            {
                var assignedClassIds = await GetTeacherAssignedClassIdsCachedAsync(uid, academicYearId);
                return allYearClasses
                    .Where(c => assignedClassIds.Contains(c.Id) &&
                                !GradeLevel.IsAfternoonSession(c.Session, c.GradeLevel))
                    .ToList();
            }

            if (User.IsInRole(UserRole.Teacher))
            {
                var assignedClassIds = await GetTeacherAssignedClassIdsCachedAsync(uid, academicYearId);
                return allYearClasses
                    .Where(c => assignedClassIds.Contains(c.Id))
                    .ToList();
            }

            return new List<ClassRoom>();
        }

        /// <summary>
        /// P2-SEC-01 FIX / SEC-APP-01 / TASK-INF-08: Kiểm tra người dùng hiện tại có quyền thao tác trên classId hay không (đệm metadata trên Redis 2 phút)
        /// </summary>
        private async Task<bool> CanAccessClassAsync(int classId)
        {
            if (classId <= 0) return false;
            if (IsLeadership) return true;

            var targetClass = await _cache.GetOrSetAsync(
                RedisAttendanceKeys.ClassMetadata(classId),
                async () => await _context.Classes
                    .AsNoTracking()
                    .Where(c => c.Id == classId)
                    .Select(c => new RedisClassMetaItem
                    {
                        Id = c.Id,
                        Name = c.Name,
                        GradeLevel = c.GradeLevel,
                        Session = c.Session,
                        AcademicYearId = c.AcademicYearId
                    })
                    .FirstOrDefaultAsync(),
                MetadataCacheTtl);

            if (targetClass == null) return false;

            if (User.IsInRole(UserRole.BranchHead))
            {
                var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;
                if (string.IsNullOrWhiteSpace(managedGrade))
                {
                    return false;
                }

                return string.Equals(targetClass.GradeLevel.Trim(), managedGrade.Trim(), StringComparison.OrdinalIgnoreCase);
            }

            if (User.IsInRole(UserRole.ProbationaryTeacher))
            {
                if (GradeLevel.IsAfternoonSession(targetClass.Session, targetClass.GradeLevel))
                {
                    return false;
                }
            }
            else if (!User.IsInRole(UserRole.Teacher))
            {
                return false;
            }

            var uid = CurrentUserId;
            if (uid <= 0) return false;

            var assignedClassIds = await GetTeacherAssignedClassIdsCachedAsync(uid, targetClass.AcademicYearId);
            return assignedClassIds.Contains(classId);
        }

        private sealed class AttendanceStatGroupProjection
        {
            public long EnrollmentId { get; init; }
            public DayOfWeek DayOfWeek { get; init; }
            public bool AttendedMass { get; init; }
            public string MassStatus { get; init; } = string.Empty;
            public bool ClassAttended { get; init; }
            public string ClassStatus { get; init; } = string.Empty;
            public int Count { get; init; }
        }

        private sealed class OfflineSyncEnrollmentProjection
        {
            public long Id { get; set; }
            public long StudentId { get; set; }
            public int ClassRoomId { get; set; }
            public string StudentCode { get; set; } = string.Empty;
            public string GradeLevel { get; set; } = string.Empty;
            public string Session { get; set; } = string.Empty;
        }
        #endregion

        // 5. Thêm 2 API điều khiển Bộ đệm Redis (Pre-warm & Sync-back tức thì) vào cuối AttendanceController.cs:
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
        public async Task<IActionResult> PreWarmRedisCache(DateTime? date)
        {
            int count = await _redisAttendance.PreWarmDailyAttendanceAndTasksAsync(date);
            return Json(new
            {
                success = true,
                cachedCount = count,
                message = $"Đã nạp sẵn {count} hồ sơ thiếu nhi và thông tin giờ học lên Redis thành công!"
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
        public async Task<IActionResult> FlushRedisToDatabase(DateTime? date)
        {
            var (classesCount, recordsCount) = await _redisAttendance.SyncDirtyAttendancesToDatabaseAsync(date);
            return Json(new
            {
                success = true,
                classesCount,
                recordsCount,
                message = classesCount > 0
                    ? $"Đã đồng bộ thành công {recordsCount} bản ghi của {classesCount} lớp từ Redis xuống PostgreSQL!"
                    : "Tất cả dữ liệu trên Redis đã được đồng bộ với PostgreSQL."
            });
        }

        #region FEAT-P4-05: Parent Attendance Dispute Review APIs

        [HttpGet]
        public async Task<IActionResult> GetClassDisputes(int classId, string status = "PENDING")
        {
            if (!await CanAccessClassAsync(classId))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền xem phản ánh của lớp này." });
            }

            var list = await _disputeService.GetDisputesForClassAsync(classId, status, User);
            return Ok(new { success = true, data = list });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReviewDispute([FromBody] ReviewAttendanceDisputeRequestDto dto)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Dữ liệu xét duyệt không hợp lệ." });
            }

            var disputeMeta = await _context.AttendanceDisputeRequests
                .AsNoTracking()
                .Where(d => d.Id == dto.DisputeId)
                .Select(d => new
                {
                    d.Id,
                    d.ClassRoomId,
                    StudentId = d.Enrollment != null ? d.Enrollment.StudentId : d.StudentId
                })
                .FirstOrDefaultAsync();

            if (disputeMeta != null)
            {
                if (!await CanAccessClassAsync(disputeMeta.ClassRoomId))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có thẩm quyền xét duyệt yêu cầu của lớp này." });
                }

                var linkedStudentId = await StaffSelfActionGuard.GetLinkedStudentIdAsync(_context, _cache, CurrentUserId);
                if (StaffSelfActionGuard.IsSelfStudentAction(linkedStudentId, disputeMeta.StudentId))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = "Bạn không có quyền tự xét duyệt yêu cầu đính chính điểm danh của chính mình." });
                }
            }

            var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "Unknown";
            var (success, message) = await _disputeService.ReviewDisputeByTeacherAsync(dto, User, ip);

            if (!success)
            {
                return BadRequest(new { success = false, message });
            }

            return Ok(new { success = true, message });
        }

        #endregion
    }
}
