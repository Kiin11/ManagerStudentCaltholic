using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.Options;
using ManagerStudentCaltholic.Models.ViewModels;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Claims;

namespace ManagerStudentCaltholic.Controllers
{
    [Authorize(Policy = "RequireStaff")]
    public class SacramentsController : Controller
    {
        private static readonly HashSet<string> AllowedCertificateExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".pdf", ".jpg", ".jpeg", ".png", ".webp"
        };

        private static readonly Dictionary<string, string> CanonicalEvaluationGrades = new(StringComparer.OrdinalIgnoreCase)
        {
            [GradeLevel.KhaiTam] = GradeLevel.KhaiTam,
            [GradeLevel.RuocLe] = GradeLevel.RuocLe,
            [GradeLevel.ThemSuc] = GradeLevel.ThemSuc,
            [GradeLevel.BaoDong] = GradeLevel.BaoDong,
            [GradeLevel.DuBi] = GradeLevel.DuBi,
            [GradeLevel.DuBiCode] = GradeLevel.DuBi
        };

        private readonly ParishDbContext _context;
        private readonly ISacramentRegistryService _sacramentService;
        private readonly ISacramentEvaluationService _evaluationService;
        private readonly IGoogleDriveStorageService _storageService;
        private readonly IImageOptimizationService _imageOptimizationService;
        private readonly GoogleDriveOptions _driveOptions;
        private readonly ILogger<SacramentsController> _logger;

        public SacramentsController(
            ParishDbContext context,
            ISacramentRegistryService sacramentService,
            ISacramentEvaluationService evaluationService,
            IGoogleDriveStorageService storageService,
            IImageOptimizationService imageOptimizationService,
            IOptions<GoogleDriveOptions> driveOptions,
            ILogger<SacramentsController> logger)
        {
            _context = context;
            _sacramentService = sacramentService;
            _evaluationService = evaluationService;
            _storageService = storageService;
            _imageOptimizationService = imageOptimizationService;
            _driveOptions = driveOptions.Value;
            _logger = logger;
        }

        private long CurrentUserId =>
            long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

        private bool IsLeadership =>
            User.IsInRole(UserRole.Admin) ||
            User.IsInRole(UserRole.SpiritualDirector) ||
            User.IsInRole(UserRole.ExecutiveBoard);

        private bool CanEditRegistry =>
            IsLeadership || User.IsInRole(UserRole.BranchHead);
        private async Task<bool> CanAccessStudentAsync(long studentId)
        {
            if (IsLeadership) return true;

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            if (currentYear == null) return false;

            var yearId = currentYear.Id;

            if (User.IsInRole(UserRole.BranchHead))
            {
                var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;
                if (string.IsNullOrWhiteSpace(managedGrade)) return false;

                var normalizedManaged = managedGrade.Trim();
                return await _context.Enrollments
                    .AsNoTracking()
                    .AnyAsync(e => e.StudentId == studentId &&
                                   e.ClassRoom.AcademicYearId == yearId &&
                                   e.ClassRoom.GradeLevel == normalizedManaged);
            }

            var uid = CurrentUserId;
            if (uid <= 0) return false;

            var assignedClasses = await _context.ClassTeachers
                .AsNoTracking()
                .Where(ct => ct.UserId == uid &&
                             ct.AcademicYearId == yearId &&
                             ct.ClassRoom.AcademicYearId == yearId)
                .Select(ct => new { ct.ClassRoomId, ct.ClassRoom.Session, ct.ClassRoom.GradeLevel })
                .ToListAsync();

            if (User.IsInRole(UserRole.ProbationaryTeacher))
            {
                assignedClasses = assignedClasses
                    .Where(c => !GradeLevel.IsAfternoonSession(c.Session, c.GradeLevel))
                    .ToList();
            }

            var assignedClassIds = assignedClasses.Select(c => c.ClassRoomId).Distinct().ToList();
            if (!assignedClassIds.Any()) return false;

            return await _context.Enrollments
                .AsNoTracking()
                .AnyAsync(e => e.StudentId == studentId &&
                               e.ClassRoom.AcademicYearId == yearId &&
                               assignedClassIds.Contains(e.ClassRoomId));
        }

        private static int CalculateAge(DateTime dob)
        {
            var today = VietnamTimeHelper.Today;
            int age = today.Year - dob.Year;
            if (dob.Date > today.AddYears(-age)) age--;
            return Math.Max(0, age);
        }

        /// <summary>
        /// 0. GET: /Sacraments/Index (Trang Tra cứu & Quản lý Sổ Bộ Bí Tích Tập Trung)
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> Index(string? search, string? grade, int? classId, int? sacramentFilter, int page = 1)
        {
            const int pageSize = 20;
            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
            var yearId = currentYear?.Id ?? 0;

            if (!string.IsNullOrWhiteSpace(grade) && !string.Equals(grade.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
            {
                grade = CanonicalEvaluationGrades.TryGetValue(grade.Trim(), out var canonicalGrade)
                    ? canonicalGrade
                    : "ALL";
            }

            // Lọc danh sách lớp theo phạm vi quyền hạn
            var classesQuery = _context.Classes.Where(c => yearId == 0 || c.AcademicYearId == yearId);
            if (!IsLeadership)
            {
                if (yearId == 0)
                {
                    classesQuery = classesQuery.Where(_ => false);
                }
                else if (User.IsInRole(UserRole.BranchHead))
                {
                    var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value;
                    classesQuery = !string.IsNullOrWhiteSpace(managedGrade)
                        ? classesQuery.Where(c => c.GradeLevel == managedGrade.Trim())
                        : classesQuery.Where(_ => false);
                }
                else
                {
                    var uid = CurrentUserId;
                    var assignedClasses = await _context.ClassTeachers
                        .AsNoTracking()
                        .Where(ct => ct.UserId == uid &&
                                     ct.AcademicYearId == yearId &&
                                     ct.ClassRoom.AcademicYearId == yearId)
                        .Select(ct => new { ct.ClassRoomId, ct.ClassRoom.Session, ct.ClassRoom.GradeLevel })
                        .ToListAsync();

                    if (User.IsInRole(UserRole.ProbationaryTeacher))
                    {
                        assignedClasses = assignedClasses
                            .Where(c => !GradeLevel.IsAfternoonSession(c.Session, c.GradeLevel))
                            .ToList();
                    }

                    var assignedIds = assignedClasses.Select(c => c.ClassRoomId).Distinct().ToList();
                    classesQuery = classesQuery.Where(c => assignedIds.Contains(c.Id));
                }
            }

            var availableClasses = await classesQuery
                .OrderBy(c => c.GradeLevel).ThenBy(c => c.Name)
                .AsNoTracking()
                .ToListAsync();

            if (!IsLeadership && User.IsInRole(UserRole.ProbationaryTeacher))
            {
                availableClasses = availableClasses
                    .Where(c => !GradeLevel.IsAfternoonSession(c.Session, c.GradeLevel))
                    .ToList();
            }

            var allowedClassIds = availableClasses.Select(c => c.Id).ToList();

            if (classId.HasValue && classId.Value > 0 && !IsLeadership && !allowedClassIds.Contains(classId.Value))
            {
                return Forbid();
            }

            // Lấy danh sách học sinh trong phạm vi (dùng SQL EXISTS thay vì nạp danh sách ID lớn vào RAM)
            IQueryable<Student> studentQuery = _context.Students.Where(s => s.IsActive).AsNoTracking();

            if (!IsLeadership)
            {
                if (allowedClassIds.Count == 0)
                {
                    studentQuery = studentQuery.Where(_ => false);
                }
                else
                {
                    studentQuery = studentQuery.Where(s => s.Enrollments.Any(e => allowedClassIds.Contains(e.ClassRoomId)));
                }
            }

            if (classId.HasValue && classId.Value > 0)
            {
                studentQuery = studentQuery.Where(s => s.Enrollments.Any(e => e.ClassRoomId == classId.Value));
            }
            else if (!string.IsNullOrWhiteSpace(grade) && grade != "ALL")
            {
                studentQuery = studentQuery.Where(s => s.Enrollments.Any(e =>
                    (yearId == 0 || e.ClassRoom.AcademicYearId == yearId) && e.ClassRoom.GradeLevel == grade));
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var kw = search.Trim().ToLower();
                studentQuery = studentQuery.Where(s =>
                    s.StudentCode.ToLower().Contains(kw) ||
                    s.ChristianName.ToLower().Contains(kw) ||
                    s.FirstName.ToLower().Contains(kw) ||
                    s.LastName.ToLower().Contains(kw) ||
                    _context.StudentSacramentRecords.Any(r => r.StudentId == s.Id && (
                        (r.RegistryBookNumber != null && r.RegistryBookNumber.ToLower().Contains(kw)) ||
                        (r.PriestName != null && r.PriestName.ToLower().Contains(kw)) ||
                        (r.GodparentName != null && r.GodparentName.ToLower().Contains(kw)))));
            }

            // Projection nhẹ thay vì materializing toàn bộ entity Student + ClassRoom + StudentSacramentRecord
            var allMatchedStudents = await studentQuery
                .OrderBy(s => s.StudentCode)
                .ThenBy(s => s.LastName)
                .Select(s => new
                {
                    s.Id,
                    s.StudentCode,
                    s.ChristianName,
                    s.FirstName,
                    s.LastName,
                    s.DateOfBirth,
                    s.BaptismDate,
                    s.ConfirmationDate
                })
                .ToListAsync();

            var allIds = allMatchedStudents.Select(s => s.Id).ToList();

            var enrollmentsByStudent = allIds.Count == 0
                ? new Dictionary<long, (string ClassName, string GradeLevel)>()
                : (await _context.Enrollments
                    .AsNoTracking()
                    .Where(e => allIds.Contains(e.StudentId) && (yearId == 0 || e.ClassRoom.AcademicYearId == yearId))
                    .Select(e => new { e.StudentId, ClassName = e.ClassRoom.Name, e.ClassRoom.GradeLevel })
                    .ToListAsync())
                    .GroupBy(e => e.StudentId)
                    .ToDictionary(g => g.Key, g => (g.First().ClassName, g.First().GradeLevel));

            var sacramentRecordsByStudent = allIds.Count == 0
                ? Enumerable.Empty<(long StudentId, int SacramentType, DateTime ReceivedDate, string? RegistryBookNumber)>().ToLookup(x => x.StudentId)
                : (await _context.StudentSacramentRecords
                    .AsNoTracking()
                    .Where(r => allIds.Contains(r.StudentId))
                    .Select(r => new { r.StudentId, r.SacramentType, r.ReceivedDate, r.RegistryBookNumber })
                    .ToListAsync())
                    .Select(r => (r.StudentId, r.SacramentType, r.ReceivedDate, r.RegistryBookNumber))
                    .ToLookup(r => r.StudentId);

            var rows = new List<StudentSacramentSummaryRow>(allMatchedStudents.Count);
            int totalBaptized = 0, totalFirstCommunion = 0, totalConfirmed = 0, totalProfession = 0;

            foreach (var s in allMatchedStudents)
            {
                enrollmentsByStudent.TryGetValue(s.Id, out var enrInfo);
                var recs = sacramentRecordsByStudent[s.Id];

                (long StudentId, int SacramentType, DateTime ReceivedDate, string? RegistryBookNumber)? rBaptism = null;
                (long StudentId, int SacramentType, DateTime ReceivedDate, string? RegistryBookNumber)? rCommunion = null;
                (long StudentId, int SacramentType, DateTime ReceivedDate, string? RegistryBookNumber)? rConfirm = null;
                (long StudentId, int SacramentType, DateTime ReceivedDate, string? RegistryBookNumber)? rProf = null;

                foreach (var r in recs)
                {
                    switch (r.SacramentType)
                    {
                        case 1: rBaptism ??= r; break;
                        case 2: rCommunion ??= r; break;
                        case 3: rConfirm ??= r; break;
                        case 4: rProf ??= r; break;
                    }
                }

                bool hasBaptism = rBaptism.HasValue || s.BaptismDate.HasValue;
                bool hasCommunion = rCommunion.HasValue;
                bool hasConfirm = rConfirm.HasValue || s.ConfirmationDate.HasValue;
                bool hasProf = rProf.HasValue;

                int age = CalculateAge(s.DateOfBirth);
                bool ageWarning = (age >= 1 && !hasBaptism) ||
                                  (age >= 10 && !hasCommunion) ||
                                  (age >= 13 && !hasConfirm) ||
                                  (age >= 16 && !hasProf);

                // Bộ lọc theo trạng thái Bí tích
                if (sacramentFilter.HasValue)
                {
                    if (sacramentFilter.Value == 1 && !hasBaptism) continue;
                    if (sacramentFilter.Value == 2 && !hasCommunion) continue;
                    if (sacramentFilter.Value == 3 && !hasConfirm) continue;
                    if (sacramentFilter.Value == 4 && !hasProf) continue;
                    if (sacramentFilter.Value == -1 && !ageWarning) continue;
                }

                if (hasBaptism) totalBaptized++;
                if (hasCommunion) totalFirstCommunion++;
                if (hasConfirm) totalConfirmed++;
                if (hasProf) totalProfession++;

                rows.Add(new StudentSacramentSummaryRow
                {
                    StudentId = s.Id,
                    StudentCode = s.StudentCode,
                    ChristianName = s.ChristianName,
                    FullName = $"{s.FirstName} {s.LastName}".Trim(),
                    DateOfBirth = s.DateOfBirth,
                    Age = age,
                    ClassName = !string.IsNullOrEmpty(enrInfo.ClassName) ? enrInfo.ClassName : "Chưa xếp lớp",
                    GradeLevel = enrInfo.GradeLevel ?? "",
                    HasBaptism = hasBaptism,
                    BaptismDateStr = rBaptism.HasValue ? rBaptism.Value.ReceivedDate.ToString("dd/MM/yyyy") : s.BaptismDate?.ToString("dd/MM/yyyy"),
                    BaptismBookNo = rBaptism?.RegistryBookNumber,
                    HasFirstCommunion = hasCommunion,
                    FirstCommunionDateStr = rCommunion?.ReceivedDate.ToString("dd/MM/yyyy"),
                    FirstCommunionBookNo = rCommunion?.RegistryBookNumber,
                    HasConfirmation = hasConfirm,
                    ConfirmationDateStr = rConfirm.HasValue ? rConfirm.Value.ReceivedDate.ToString("dd/MM/yyyy") : s.ConfirmationDate?.ToString("dd/MM/yyyy"),
                    ConfirmationBookNo = rConfirm?.RegistryBookNumber,
                    HasProfessionOfFaith = hasProf,
                    ProfessionDateStr = rProf?.ReceivedDate.ToString("dd/MM/yyyy"),
                    ProfessionBookNo = rProf?.RegistryBookNumber,
                    HasAgeWarning = ageWarning
                });
            }

            int totalCount = rows.Count;
            int totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
            page = Math.Max(1, Math.Min(page, totalPages));

            var vm = new SacramentRegistryIndexViewModel
            {
                SearchKeyword = search,
                SelectedGrade = grade ?? "ALL",
                SelectedClassId = classId,
                SacramentFilter = sacramentFilter,
                CurrentPage = page,
                TotalPages = totalPages,
                TotalStudents = totalCount,
                TotalBaptized = totalBaptized,
                TotalFirstCommunion = totalFirstCommunion,
                TotalConfirmed = totalConfirmed,
                TotalProfessionOfFaith = totalProfession,
                AvailableClasses = availableClasses,
                Rows = rows.Skip((page - 1) * pageSize).Take(pageSize).ToList()
            };

            return View(vm);
        }

        /// <summary>
        /// 1. GET: /Sacraments/GetRecords/{id} (Lấy Timeline 4 Bí tích & Cảnh báo thiếu Bí tích)
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> GetRecords(long id)
        {
            var student = await _context.Students
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == id);

            if (student == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy hồ sơ thiếu nhi." });
            }

            if (!await CanAccessStudentAsync(id))
            {
                return Forbid();
            }

            int currentAge = CalculateAge(student.DateOfBirth);
            var timeline = await _sacramentService.GetStudentSacramentsAsync(id);
            var recordIds = timeline
                .Where(t => t.Id > 0)
                .Select(t => t.Id)
                .Distinct()
                .ToList();

            if (recordIds.Count > 0)
            {
                var certMap = await _storageService.GetMediaMapForEntitiesAsync(
                    nameof(StudentSacramentRecord),
                    recordIds,
                    CloudMediaCategory.SacramentDoc,
                    HttpContext.RequestAborted);

                foreach (var item in timeline)
                {
                    if (item.Id > 0 && certMap.TryGetValue(item.Id, out var certs))
                    {
                        item.Certificates = certs;
                    }
                }
            }

            var missingAlerts = await _sacramentService.GetMissingSacramentsAsync(id, currentAge);

            return Json(new StudentSacramentTimelineResponseDto
            {
                Success = true,
                StudentId = student.Id,
                StudentCode = student.StudentCode,
                ChristianName = student.ChristianName,
                FullName = $"{student.FirstName} {student.LastName}".Trim(),
                DateOfBirthDisplay = student.DateOfBirth.ToString("dd/MM/yyyy"),
                CurrentAge = currentAge,
                CanEdit = CanEditRegistry,
                Timeline = timeline,
                MissingAlerts = missingAlerts
            });
        }

        /// <summary>
        /// 2. POST: /Sacraments/SaveRecord (Thêm mới hoặc cập nhật Sổ bộ Bí tích + Ghi Audit Log)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
        public async Task<IActionResult> SaveRecord([FromBody] SaveSacramentRecordRequestDto dto)
        {
            if (dto == null || !ModelState.IsValid)
            {
                var firstErr = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage
                               ?? "Dữ liệu Sổ bộ Bí tích không hợp lệ.";
                return BadRequest(new { success = false, message = firstErr });
            }

            var student = await _context.Students
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == dto.StudentId);

            if (student == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy hồ sơ thiếu nhi." });
            }

            if (!await CanAccessStudentAsync(dto.StudentId))
            {
                return Forbid();
            }

            if (dto.ReceivedDate.Date < student.DateOfBirth.Date)
            {
                return BadRequest(new
                {
                    success = false,
                    message = $"Ngày lãnh nhận Bí tích ({dto.ReceivedDate:dd/MM/yyyy}) không được nhỏ hơn Ngày sinh ({student.DateOfBirth:dd/MM/yyyy}) của thiếu nhi!"
                });
            }

            var operatorName = User.Identity?.Name ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "Staff";

            try
            {
                var savedRecord = await _sacramentService.AddOrUpdateSacramentRecordAsync(dto, operatorName);

                _logger.LogInformation(
                    "AUDIT SACRAMENT_UPSERT: User={Operator} saved SacramentType={Type} for StudentId={StudentId} ({StudentCode}), BookNo='{BookNo}', Parish='{Parish}', Priest='{Priest}'",
                    operatorName, dto.SacramentType, student.Id, student.StudentCode,
                    savedRecord.RegistryBookNumber ?? "N/A", savedRecord.ParishName, savedRecord.PriestName ?? "N/A");

                return Json(new
                {
                    success = true,
                    recordId = savedRecord.Id,
                    message = "Đã lưu thông tin Sổ bộ Bí tích thành công!"
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi lưu Sổ bộ Bí tích cho StudentId={StudentId}", dto.StudentId);
                return StatusCode(500, new
                {
                    success = false,
                    message = "Đã xảy ra lỗi hệ thống khi lưu Sổ bộ Bí tích."
                });
            }
        }

        /// <summary>
        /// 3. POST: /Sacraments/DeleteRecord (Xóa mềm bản ghi Bí tích + Ghi Audit Log)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
        public async Task<IActionResult> DeleteRecord([FromBody] DeleteSacramentRecordRequestDto dto)
        {
            if (dto == null || !ModelState.IsValid)
            {
                return BadRequest(new { success = false, message = "Yêu cầu xóa không hợp lệ." });
            }

            if (!await CanAccessStudentAsync(dto.StudentId))
            {
                return Forbid();
            }

            var operatorName = User.Identity?.Name ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "Staff";

            bool deleted = await _sacramentService.DeleteSacramentRecordAsync(dto.RecordId, dto.StudentId, operatorName);
            if (!deleted)
            {
                return NotFound(new { success = false, message = "Không tìm thấy bản ghi Sổ bộ Bí tích cần xóa." });
            }

            _logger.LogInformation(
                "AUDIT SACRAMENT_DELETE: User={Operator} soft-deleted SacramentRecordId={RecordId} of StudentId={StudentId}",
                operatorName, dto.RecordId, dto.StudentId);

            return Json(new
            {
                success = true,
                message = "Đã xóa bản ghi khỏi Sổ bộ Bí tích."
            });
        }

        /// <summary>
        /// 3B. POST: /Sacraments/UploadCertificate (Tải lên chứng nhận / giấy phép Bí tích)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
        public async Task<IActionResult> UploadCertificate([FromForm] long recordId, IFormFile certificateFile)
        {
            if (recordId <= 0)
            {
                return BadRequest(new { success = false, message = "Mã bản ghi Sổ bộ Bí tích không hợp lệ." });
            }

            var record = await _context.StudentSacramentRecords
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == recordId);

            if (record == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy bản ghi Sổ bộ Bí tích." });
            }

            if (!await CanAccessStudentAsync(record.StudentId))
            {
                return Forbid();
            }

            if (certificateFile == null || certificateFile.Length <= 0)
            {
                return BadRequest(new { success = false, message = "Vui lòng chọn tệp chứng nhận Bí tích hợp lệ." });
            }

            long maxDocumentBytes = _driveOptions.MaxDocumentBytes > 0 ? _driveOptions.MaxDocumentBytes : 10 * 1024 * 1024;
            if (certificateFile.Length > maxDocumentBytes)
            {
                return BadRequest(new
                {
                    success = false,
                    message = $"Dung lượng tệp chứng nhận vượt quá giới hạn tối đa ({maxDocumentBytes / (1024 * 1024)} MB)."
                });
            }

            var ext = Path.GetExtension(certificateFile.FileName)?.Trim() ?? string.Empty;
            if (!AllowedCertificateExtensions.Contains(ext))
            {
                return BadRequest(new
                {
                    success = false,
                    message = "Định dạng tệp không hợp lệ. Chỉ chấp nhận .pdf, .jpg, .jpeg, .png, .webp."
                });
            }

            CloudMediaFile media;
            var operatorName = User.Identity?.Name ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "Staff";

            try
            {
                await using var rawStream = certificateFile.OpenReadStream();
                Stream uploadStream;
                string uploadContentType;
                string uploadFileName;
                bool disposeUploadStream = false;

                if (string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    Stream pdfStream = rawStream;
                    if (!pdfStream.CanSeek)
                    {
                        var tempPdfPath = Path.Combine(Path.GetTempPath(), $"sac_pdf_{Guid.NewGuid():N}.tmp");
                        var fs = new FileStream(tempPdfPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                        await rawStream.CopyToAsync(fs, 65536, HttpContext.RequestAborted);
                        fs.Position = 0;
                        pdfStream = fs;
                        disposeUploadStream = true;
                    }
                    else
                    {
                        pdfStream.Position = 0;
                    }

                    byte[] header = new byte[4];
                    int bytesRead = await pdfStream.ReadAsync(header.AsMemory(0, 4), HttpContext.RequestAborted);
                    if (bytesRead < 4 || header[0] != 0x25 || header[1] != 0x50 || header[2] != 0x44 || header[3] != 0x46)
                    {
                        if (disposeUploadStream)
                        {
                            await pdfStream.DisposeAsync();
                        }

                        return BadRequest(new { success = false, message = "Tệp PDF không hợp lệ (sai chữ ký tệp %PDF)." });
                    }

                    pdfStream.Position = 0;
                    uploadStream = pdfStream;
                    uploadContentType = "application/pdf";
                    uploadFileName = string.IsNullOrWhiteSpace(certificateFile.FileName)
                        ? $"sacrament_cert_{record.Id}.pdf"
                        : Path.GetFileName(certificateFile.FileName);
                }
                else
                {
                    var opt = await _imageOptimizationService.OptimizeToWebpAsync(
                        rawStream,
                        maxWidth: 1800,
                        maxHeight: 1800,
                        quality: 82,
                        ct: HttpContext.RequestAborted);

                    uploadStream = opt.OptimizedStream;
                    disposeUploadStream = true;
                    uploadContentType = opt.ContentType;
                    uploadFileName = string.IsNullOrWhiteSpace(certificateFile.FileName)
                        ? $"sacrament_cert_{record.Id}{opt.FileExtension}"
                        : Path.ChangeExtension(Path.GetFileName(certificateFile.FileName), opt.FileExtension);
                }

                try
                {
                    media = await _storageService.UploadAsync(new CloudUploadRequest
                    {
                        Content = uploadStream,
                        OriginalFileName = uploadFileName,
                        ContentType = uploadContentType,
                        Category = CloudMediaCategory.SacramentDoc,
                        EntityName = nameof(StudentSacramentRecord),
                        EntityId = record.Id,
                        FolderSegments = new[] { "Sacraments_Docs" },
                        UploadedBy = operatorName,
                        UploadedByUserId = CurrentUserId > 0 ? CurrentUserId : null,
                        AllowLocalFallback = true
                    }, HttpContext.RequestAborted);
                }
                finally
                {
                    if (disposeUploadStream)
                    {
                        await uploadStream.DisposeAsync();
                    }
                }
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi tải lên chứng nhận Bí tích cho SacramentRecordId={RecordId}", recordId);
                return StatusCode(500, new { success = false, message = "Không thể lưu tệp chứng nhận Bí tích. Vui lòng thử lại." });
            }

            _logger.LogInformation(
                "AUDIT SACRAMENT_CERT_UPLOAD: User={Operator} uploaded CloudMediaId={MediaId} ({FileName}) for SacramentRecordId={RecordId}, StudentId={StudentId}",
                operatorName, media.Id, media.OriginalFileName, record.Id, record.StudentId);

            var summaryDto = new CloudMediaSummaryDto
            {
                Id = media.Id,
                Category = media.Category,
                EntityName = media.EntityName,
                EntityId = media.EntityId,
                OriginalFileName = media.OriginalFileName,
                ContentType = media.ContentType,
                FileSize = media.FileSize,
                StorageProvider = media.StorageProvider,
                ExternalFileId = media.ExternalFileId,
                DriveFolderPath = media.DriveFolderPath,
                SyncStatus = media.SyncStatus,
                RetryCount = media.RetryCount,
                LastError = media.LastError,
                UploadedBy = media.UploadedBy,
                CreatedAt = media.CreatedAt,
                SyncedAt = media.SyncedAt,
                ProxyUrl = $"/CloudMedia/File/{media.Id}"
            };

            return Json(new
            {
                success = true,
                message = "Đã tải lên chứng nhận Bí tích thành công!",
                data = summaryDto
            });
        }

        /// <summary>
        /// 3C. POST: /Sacraments/DeleteCertificate (Xóa tệp chứng nhận Bí tích)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
        public async Task<IActionResult> DeleteCertificate([FromForm] long cloudMediaFileId)
        {
            if (cloudMediaFileId <= 0)
            {
                return BadRequest(new { success = false, message = "Mã tệp chứng nhận không hợp lệ." });
            }

            var media = await _context.CloudMediaFiles
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == cloudMediaFileId);

            if (media == null
                || !string.Equals(media.Category, CloudMediaCategory.SacramentDoc, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(media.EntityName, nameof(StudentSacramentRecord), StringComparison.OrdinalIgnoreCase)
                || !media.EntityId.HasValue)
            {
                return NotFound(new { success = false, message = "Không tìm thấy chứng nhận Bí tích cần xóa." });
            }

            var record = await _context.StudentSacramentRecords
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == media.EntityId.Value);

            if (record == null)
            {
                return NotFound(new { success = false, message = "Không tìm thấy bản ghi Bí tích liên kết." });
            }

            if (!await CanAccessStudentAsync(record.StudentId))
            {
                return Forbid();
            }

            bool deleted = await _storageService.DeleteAsync(cloudMediaFileId, deletePhysicalOnDrive: true, HttpContext.RequestAborted);
            if (!deleted)
            {
                return NotFound(new { success = false, message = "Không tìm thấy chứng nhận Bí tích cần xóa." });
            }

            var operatorName = User.Identity?.Name ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "Staff";
            _logger.LogInformation(
                "AUDIT SACRAMENT_CERT_DELETE: User={Operator} deleted CloudMediaId={MediaId} of SacramentRecordId={RecordId}, StudentId={StudentId}",
                operatorName, cloudMediaFileId, record.Id, record.StudentId);

            return Json(new
            {
                success = true,
                message = "Đã xóa chứng nhận Bí tích thành công."
            });
        }

        private async Task<(bool Allowed, string? ManagedGrade, string? ErrorMessage)> ValidateBranchHeadScopeAsync(
            long? batchId,
            string? requestedGrade,
            int? classId)
        {
            if (!(User.IsInRole(UserRole.BranchHead) && !IsLeadership))
            {
                return (true, null, null);
            }

            var managedGrade = User.FindFirst("ManagedGradeLevel")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(managedGrade))
            {
                return (false, null, "Tài khoản Trưởng khối chưa được gán khối phụ trách.");
            }

            if (batchId.HasValue && batchId.Value > 0)
            {
                var batch = await _context.SacramentApprovalBatches
                    .AsNoTracking()
                    .Where(b => b.Id == batchId.Value)
                    .Select(b => new { b.Id, b.GradeLevel })
                    .FirstOrDefaultAsync();

                if (batch == null || !string.Equals(batch.GradeLevel.Trim(), managedGrade, StringComparison.OrdinalIgnoreCase))
                {
                    return (false, managedGrade, "Bạn không có quyền truy cập tờ trình xét duyệt của khối khác.");
                }
            }

            if (!string.IsNullOrWhiteSpace(requestedGrade) &&
                !string.Equals(requestedGrade.Trim(), managedGrade, StringComparison.OrdinalIgnoreCase))
            {
                return (false, managedGrade, "Bạn không có quyền truy cập dữ liệu xét duyệt của khối khác.");
            }

            if (classId.HasValue && classId.Value > 0)
            {
                var cls = await _context.Classes
                    .AsNoTracking()
                    .Where(c => c.Id == classId.Value)
                    .Select(c => new { c.Id, c.GradeLevel })
                    .FirstOrDefaultAsync();

                if (cls == null || !string.Equals(cls.GradeLevel.Trim(), managedGrade, StringComparison.OrdinalIgnoreCase))
                {
                    return (false, managedGrade, "Bạn không có quyền truy cập lớp học của khối khác.");
                }
            }

            return (true, managedGrade, null);
        }

        /// <summary>
        /// 4. GET: /Sacraments/Evaluation (Dashboard tự động xét duyệt điều kiện Bí tích - TASK-P3-04.3)
        /// </summary>
        [HttpGet]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
        public async Task<IActionResult> Evaluation(
            int? academicYearId,
            string? grade,
            int? classId,
            int? sacramentType,
            decimal minAvg = 5.0m,
            double minAtt = 80.0,
            bool reqExam = true,
            decimal minExam = 5.0m,
            long? batchId = null)
        {
            string selectedGrade = GradeLevel.RuocLe;
            if (!string.IsNullOrWhiteSpace(grade))
            {
                if (!CanonicalEvaluationGrades.TryGetValue(grade.Trim(), out var canonicalGrade))
                {
                    return BadRequest("Khối xét duyệt không hợp lệ.");
                }
                selectedGrade = canonicalGrade;
            }

            var scopeCheck = await ValidateBranchHeadScopeAsync(batchId, requestedGrade: null, classId);
            if (!scopeCheck.Allowed)
            {
                return Forbid();
            }

            if (!string.IsNullOrWhiteSpace(scopeCheck.ManagedGrade))
            {
                selectedGrade = scopeCheck.ManagedGrade;
            }

            var currentYear = await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent)
                              ?? await _context.AcademicYears.OrderByDescending(y => y.StartDate).AsNoTracking().FirstOrDefaultAsync();

            int targetYearId = academicYearId ?? currentYear?.Id ?? 0;
            int targetSacType = sacramentType ?? _evaluationService.InferDefaultSacramentTypeByGrade(selectedGrade);

            var vm = await _evaluationService.EvaluateCandidatesAsync(
                targetYearId,
                selectedGrade,
                classId,
                targetSacType,
                minAvg,
                minAtt,
                reqExam,
                minExam,
                batchId);

            vm.CanApprove = IsLeadership;
            return View(vm);
        }

        /// <summary>
        /// 5. POST: /Sacraments/SaveApprovalBatch (Lưu nháp Tờ trình xét duyệt Bí tích - TASK-P3-04.3)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
        public async Task<IActionResult> SaveApprovalBatch([FromBody] SaveSacramentApprovalBatchRequestDto dto)
        {
            if (dto == null || !ModelState.IsValid)
            {
                var err = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage
                          ?? "Dữ liệu tờ trình xét duyệt không hợp lệ.";
                return BadRequest(new { success = false, message = err });
            }

            if (string.IsNullOrWhiteSpace(dto.GradeLevel) ||
                !CanonicalEvaluationGrades.TryGetValue(dto.GradeLevel.Trim(), out var canonicalGrade))
            {
                return BadRequest(new { success = false, message = "Khối xét duyệt không hợp lệ." });
            }

            dto.GradeLevel = canonicalGrade;

            var scopeCheck = await ValidateBranchHeadScopeAsync(dto.BatchId, dto.GradeLevel, dto.ClassRoomId);
            if (!scopeCheck.Allowed)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    message = scopeCheck.ErrorMessage ?? "Bạn không có quyền thao tác tờ trình của khối khác."
                });
            }

            var operatorName = User.FindFirst("FullName")?.Value ?? User.Identity?.Name ?? "Ban Điều Hành";

            try
            {
                var savedBatch = await _evaluationService.SaveDraftBatchAsync(dto, operatorName);
                return Json(new
                {
                    success = true,
                    batchId = savedBatch.Id,
                    message = $"Đã lưu tờ trình xét duyệt #{savedBatch.Id} ({savedBatch.Title}) thành công!"
                });
            }
            catch (UnauthorizedAccessException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { success = false, message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi lưu tờ trình xét duyệt Bí tích");
                return StatusCode(500, new { success = false, message = "Đã xảy ra lỗi hệ thống khi lưu tờ trình." });
            }
        }

        /// <summary>
        /// 6. POST: /Sacraments/ApproveBatch (Cha Xứ / BĐH Phê duyệt chính thức & Đẩy vào Sổ bộ Bí tích - TASK-P3-04.4)
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard}")]
        public async Task<IActionResult> ApproveBatch([FromBody] ApproveSacramentBatchRequestDto dto)
        {
            if (dto == null || dto.BatchId <= 0)
            {
                return BadRequest(new { success = false, message = "Mã đợt xét duyệt không hợp lệ." });
            }

            var approverName = User.FindFirst("FullName")?.Value ?? User.Identity?.Name ?? "Ban Điều Hành";
            var (success, syncedCount, message) = await _evaluationService.ApproveBatchAndSyncToRegistryAsync(dto.BatchId, approverName);

            if (!success)
            {
                return BadRequest(new { success = false, message });
            }

            return Json(new
            {
                success = true,
                syncedCount,
                message
            });
        }

        /// <summary>
        /// 7. GET: /Sacraments/ExportApprovalExcel (Xuất file Excel danh sách xét duyệt trình Cha Xứ - TASK-P3-04.4)
        /// </summary>
        [HttpGet]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
        public async Task<IActionResult> ExportApprovalExcel(
            int academicYearId,
            string grade = "Rước Lễ",
            int? classId = null,
            int sacramentType = 2,
            decimal minAvg = 5.0m,
            double minAtt = 80.0,
            bool reqExam = true,
            decimal minExam = 5.0m,
            long? batchId = null)
        {
            if (string.IsNullOrWhiteSpace(grade) ||
                !CanonicalEvaluationGrades.TryGetValue(grade.Trim(), out var canonicalGrade))
            {
                return BadRequest("Khối xét duyệt không hợp lệ.");
            }

            string? requestedGradeCheck = (batchId.HasValue && batchId.Value > 0 && !Request.Query.ContainsKey("grade"))
                ? null
                : canonicalGrade;

            var scopeCheck = await ValidateBranchHeadScopeAsync(batchId, requestedGradeCheck, classId);
            if (!scopeCheck.Allowed)
            {
                return Forbid();
            }

            var effectiveGrade = !string.IsNullOrWhiteSpace(scopeCheck.ManagedGrade)
                ? scopeCheck.ManagedGrade
                : canonicalGrade;

            var excelBytes = await _evaluationService.ExportApprovalSheetToExcelAsync(
                academicYearId, effectiveGrade, classId, sacramentType, minAvg, minAtt, reqExam, minExam, batchId);

            var fileName = $"ToTrinh_XetDuyet_BiTich_{effectiveGrade.Replace(" ", "_")}_{VietnamTimeHelper.Now:yyyyMMdd}.xlsx";
            return File(excelBytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }

        /// <summary>
        /// 8. GET: /Sacraments/PrintApprovalSheet (Bản in A4 Biên bản đệ trình Cha Xứ ký duyệt - TASK-P3-04.4)
        /// </summary>
        [HttpGet]
        [Authorize(Roles = $"{UserRole.Admin},{UserRole.SpiritualDirector},{UserRole.ExecutiveBoard},{UserRole.BranchHead}")]
        public async Task<IActionResult> PrintApprovalSheet(
            int academicYearId,
            string grade = "Rước Lễ",
            int? classId = null,
            int sacramentType = 2,
            decimal minAvg = 5.0m,
            double minAtt = 80.0,
            bool reqExam = true,
            decimal minExam = 5.0m,
            long? batchId = null,
            bool onlyApproved = true)
        {
            if (string.IsNullOrWhiteSpace(grade) ||
                !CanonicalEvaluationGrades.TryGetValue(grade.Trim(), out var canonicalGrade))
            {
                return BadRequest("Khối xét duyệt không hợp lệ.");
            }

            string? requestedGradeCheck = (batchId.HasValue && batchId.Value > 0 && !Request.Query.ContainsKey("grade"))
                ? null
                : canonicalGrade;

            var scopeCheck = await ValidateBranchHeadScopeAsync(batchId, requestedGradeCheck, classId);
            if (!scopeCheck.Allowed)
            {
                return Forbid();
            }

            var effectiveGrade = !string.IsNullOrWhiteSpace(scopeCheck.ManagedGrade)
                ? scopeCheck.ManagedGrade
                : canonicalGrade;

            var vm = await _evaluationService.EvaluateCandidatesAsync(
                academicYearId, effectiveGrade, classId, sacramentType, minAvg, minAtt, reqExam, minExam, batchId);

            if (onlyApproved)
            {
                vm.Candidates = vm.Candidates.Where(c => c.IsApprovedForSacrament && !c.AlreadyReceivedSacrament).ToList();
            }

            return View(vm);
        }
    }
}