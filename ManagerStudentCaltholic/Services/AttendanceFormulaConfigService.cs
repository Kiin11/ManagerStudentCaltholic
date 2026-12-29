using System.Security.Claims;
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
    /// FEAT-ATT-SAMPLE (TASK-ATT-09): Quản lý cấu hình công thức chấm điểm chuyên cần 2 tầng:
    /// - PARISH_SAMPLE (ClassId = NULL): Admin / Ban Điều Hành (ExecutiveBoard) quản trị & đính kèm PDF quy định trên CloudMediaFiles.
    /// - CLASS_CUSTOM (ClassId != NULL): GLV Chủ nhiệm (UserRole.Teacher + ClassTeachers.RoleInClass = 'HEAD') tùy chỉnh riêng lớp mình
    ///   hoặc khôi phục (Reset) về mẫu chuẩn Giáo xứ.
    /// </summary>
    public class AttendanceFormulaConfigService : IAttendanceFormulaConfigService
    {
        private const long MaxPdfSizeBytes = 15L * 1024 * 1024; // 15 MB
        private static readonly byte[] PdfMagicBytes = { 0x25, 0x50, 0x44, 0x46, 0x2D }; // "%PDF-"

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private readonly ParishDbContext _context;
        private readonly IGoogleDriveStorageService? _storageService;
        private readonly ILogger<AttendanceFormulaConfigService> _logger;

        public AttendanceFormulaConfigService(
            ParishDbContext context,
            IGoogleDriveStorageService? storageService,
            ILogger<AttendanceFormulaConfigService> logger)
        {
            _context = context;
            _storageService = storageService;
            _logger = logger;
        }

        public static bool CanUserManageParishSample(ClaimsPrincipal user) =>
            user?.Identity?.IsAuthenticated == true
            && (user.IsInRole(UserRole.Admin) || user.IsInRole(UserRole.ExecutiveBoard));

        private static long GetUserId(ClaimsPrincipal user)
        {
            var raw = user?.FindFirstValue(ClaimTypes.NameIdentifier);
            return long.TryParse(raw, out var id) ? id : 0;
        }

        private async Task<bool> IsHeadTeacherOfClassAsync(ClaimsPrincipal user, int classId, int academicYearId)
        {
            if (user?.Identity?.IsAuthenticated != true || !user.IsInRole(UserRole.Teacher))
                return false;

            long uid = GetUserId(user);
            if (uid <= 0) return false;

            return await _context.ClassTeachers
                .AsNoTracking()
                .AnyAsync(ct => ct.UserId == uid
                             && ct.ClassRoomId == classId
                             && ct.AcademicYearId == academicYearId
                             && ct.RoleInClass == AttendanceScoreReviewService.HomeroomRoleInClass);
        }

        public async Task<(AttendanceHybridFormulaDto Formula, AttendanceFormulaSourceInfoDto Source)> GetEffectiveConfigAsync(
            int academicYearId,
            int semester,
            int classId,
            string? className,
            string? gradeLevel,
            int attendanceWeight,
            ClaimsPrincipal user,
            bool isGradeLocked,
            AttendanceGradingConfigFallbackDto? legacyFallback = null)
        {
            int normalizedSem = semester == 2 ? 2 : 1;
            int safeWeight = Math.Clamp(attendanceWeight, 1, 5);
            bool isExemptDefault = AttendanceHybridFormulaEngine.IsSundayMassExemptClass(className, gradeLevel);

            bool canManageSample = CanUserManageParishSample(user);
            bool canCustomize = !isGradeLocked && await IsHeadTeacherOfClassAsync(user, classId, academicYearId);

            var parishSample = await _context.AttendanceFormulaConfigs
                .Include(c => c.ReferencePdfFile)
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.AcademicYearId == academicYearId
                                       && c.Semester == normalizedSem
                                       && c.ScopeType == AttendanceFormulaScopeType.ParishSample
                                       && c.ClassId == null);

            var classCustom = classId > 0
                ? await _context.AttendanceFormulaConfigs
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.AcademicYearId == academicYearId
                                           && c.Semester == normalizedSem
                                           && c.ScopeType == AttendanceFormulaScopeType.ClassCustom
                                           && c.ClassId == classId)
                : null;

            long? pdfId = parishSample?.ReferencePdfFileId;
            string? pdfName = parishSample?.ReferencePdfFile?.OriginalFileName;
            string? pdfUrl = pdfId.HasValue ? $"/media/{pdfId.Value}" : null;

            // 1. Ưu tiên cao nhất: CLASS_CUSTOM của lớp
            if (classCustom != null)
            {
                var parsed = TryDeserializeFormula(classCustom.FormulaJson);
                if (parsed != null)
                {
                    parsed.AttendanceColumnWeight = safeWeight;
                    return (parsed, new AttendanceFormulaSourceInfoDto
                    {
                        ScopeType = AttendanceFormulaScopeType.ClassCustom,
                        ScopeLabel = "Tùy chỉnh riêng của lớp",
                        IsClassCustom = true,
                        HasParishSample = parishSample != null,
                        ReferencePdfFileId = pdfId,
                        ReferencePdfFileName = pdfName,
                        ReferencePdfUrl = pdfUrl,
                        UpdatedAt = classCustom.UpdatedAt,
                        UpdatedBy = classCustom.UpdatedBy,
                        CanManageParishSample = canManageSample,
                        CanCustomizeClassFormula = canCustomize,
                        IsSundayMassExemptDefault = isExemptDefault
                    });
                }
            }

            // 2. Kế thừa Mẫu chuẩn toàn Giáo xứ (PARISH_SAMPLE)
            if (parishSample != null)
            {
                var parsed = TryDeserializeFormula(parishSample.FormulaJson);
                if (parsed != null)
                {
                    parsed.AttendanceColumnWeight = safeWeight;

                    // Tự động miễn cột Đi lễ CN cho Tiền khai tâm, Khai tâm 1A, 1B khi kế thừa mẫu chuẩn
                    if (isExemptDefault
                        && string.Equals(parsed.FormulaMode, AttendanceFormulaModes.ParishStandard, StringComparison.OrdinalIgnoreCase)
                        && parsed.ParishRule != null
                        && parsed.ParishRule.AutoExemptLowerKhaiTam
                        && parsed.ParishRule.SundayMassRule != null)
                    {
                        parsed.ParishRule.SundayMassRule.IncludeSundayMass = false;
                    }

                    return (parsed, new AttendanceFormulaSourceInfoDto
                    {
                        ScopeType = AttendanceFormulaScopeType.ParishSample,
                        ScopeLabel = isExemptDefault
                            ? "Đang dùng: Mẫu chuẩn Giáo xứ (Miễn Đi lễ CN)"
                            : "Đang dùng: Mẫu chuẩn Giáo xứ",
                        IsClassCustom = false,
                        HasParishSample = true,
                        ReferencePdfFileId = pdfId,
                        ReferencePdfFileName = pdfName,
                        ReferencePdfUrl = pdfUrl,
                        UpdatedAt = parishSample.UpdatedAt,
                        UpdatedBy = parishSample.UpdatedBy,
                        CanManageParishSample = canManageSample,
                        CanCustomizeClassFormula = canCustomize,
                        IsSundayMassExemptDefault = isExemptDefault
                    });
                }
            }

            // 3. Fallback cấu hình cũ trong AttendanceGradingConfigs (nếu có trước khi seed PARISH_SAMPLE)
            if (legacyFallback != null && !string.IsNullOrWhiteSpace(legacyFallback.FormulaJson))
            {
                var legacy = TryDeserializeFormula(legacyFallback.FormulaJson);
                if (legacy != null)
                {
                    legacy.AttendanceColumnWeight = safeWeight;
                    return (legacy, new AttendanceFormulaSourceInfoDto
                    {
                        ScopeType = AttendanceFormulaScopeType.ClassCustom,
                        ScopeLabel = "Cấu hình lớp (Cũ)",
                        IsClassCustom = true,
                        HasParishSample = false,
                        ReferencePdfFileId = pdfId,
                        ReferencePdfFileName = pdfName,
                        ReferencePdfUrl = pdfUrl,
                        UpdatedAt = legacyFallback.UpdatedAt,
                        UpdatedBy = legacyFallback.UpdatedBy,
                        CanManageParishSample = canManageSample,
                        CanCustomizeClassFormula = canCustomize,
                        IsSundayMassExemptDefault = isExemptDefault
                    });
                }
            }

            // 4. Mặc định hệ thống (Quy ước 2026-2027)
            var preset = AttendanceHybridFormulaDto.CreateParishStandard(safeWeight, !isExemptDefault);
            return (preset, new AttendanceFormulaSourceInfoDto
            {
                ScopeType = "DEFAULT",
                ScopeLabel = isExemptDefault
                    ? "Mặc định: Quy ước 2026–2027 (Miễn Đi lễ CN)"
                    : "Mặc định: Quy ước 2026–2027",
                IsClassCustom = false,
                HasParishSample = false,
                ReferencePdfFileId = pdfId,
                ReferencePdfFileName = pdfName,
                ReferencePdfUrl = pdfUrl,
                CanManageParishSample = canManageSample,
                CanCustomizeClassFormula = canCustomize,
                IsSundayMassExemptDefault = isExemptDefault
            });
        }

        public async Task<ParishSampleConfigResponseDto> GetParishSampleAsync(int academicYearId, int semester)
        {
            int normalizedSem = semester == 2 ? 2 : 1;
            var sample = await _context.AttendanceFormulaConfigs
                .Include(c => c.ReferencePdfFile)
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.AcademicYearId == academicYearId
                                       && c.Semester == normalizedSem
                                       && c.ScopeType == AttendanceFormulaScopeType.ParishSample
                                       && c.ClassId == null);

            if (sample == null)
            {
                return new ParishSampleConfigResponseDto
                {
                    AcademicYearId = academicYearId,
                    Semester = normalizedSem,
                    Exists = false,
                    Formula = AttendanceHybridFormulaDto.CreateParishStandard(2, true)
                };
            }

            var formula = TryDeserializeFormula(sample.FormulaJson)
                ?? AttendanceHybridFormulaDto.CreateParishStandard(2, true);

            return new ParishSampleConfigResponseDto
            {
                AcademicYearId = academicYearId,
                Semester = normalizedSem,
                Exists = true,
                Formula = formula,
                ReferencePdfFileId = sample.ReferencePdfFileId,
                ReferencePdfFileName = sample.ReferencePdfFile?.OriginalFileName,
                ReferencePdfUrl = sample.ReferencePdfFileId.HasValue ? $"/media/{sample.ReferencePdfFileId.Value}" : null,
                UpdatedAt = sample.UpdatedAt,
                UpdatedBy = sample.UpdatedBy
            };
        }

        public async Task<(bool Success, int StatusCode, string Message, ParishSampleConfigResponseDto? Data)> SaveParishSampleAsync(
            ClaimsPrincipal user,
            int academicYearId,
            int semester,
            AttendanceHybridFormulaDto formula,
            IFormFile? pdfFile,
            CancellationToken ct = default)
        {
            if (!CanUserManageParishSample(user))
            {
                return (false, StatusCodes.Status403Forbidden, "Chỉ Admin hoặc Ban Điều Hành mới có quyền cập nhật Mẫu công thức chuẩn Giáo xứ.", null);
            }

            int normalizedSem = semester == 2 ? 2 : 1;
            var (valid, err, _) = AttendanceHybridFormulaEngine.ValidateFormula(formula);
            if (!valid)
            {
                return (false, StatusCodes.Status400BadRequest, err ?? "Công thức mẫu không hợp lệ.", null);
            }

            var year = await _context.AcademicYears
                .AsNoTracking()
                .FirstOrDefaultAsync(y => y.Id == academicYearId, ct);

            if (year == null)
            {
                return (false, StatusCodes.Status404NotFound, "Không tìm thấy niên khóa.", null);
            }

            long? uploadedPdfId = null;
            string? uploadedPdfName = null;

            if (pdfFile != null)
            {
                var pdfValidationError = await ValidatePdfFileAsync(pdfFile, ct);
                if (pdfValidationError != null)
                {
                    return (false, StatusCodes.Status400BadRequest, pdfValidationError, null);
                }

                if (_storageService == null)
                {
                    return (false, StatusCodes.Status500InternalServerError, "Dịch vụ lưu trữ Google Drive chưa được cấu hình.", null);
                }

                await using var stream = pdfFile.OpenReadStream();
                var media = await _storageService.UploadAsync(new CloudUploadRequest
                {
                    Content = stream,
                    OriginalFileName = pdfFile.FileName,
                    ContentType = "application/pdf",
                    Category = CloudMediaCategory.AttendanceRulePdf,
                    EntityName = nameof(AttendanceFormulaConfig),
                    FolderSegments = new[] { "AttendanceRules", year.Name },
                    UploadedBy = user.Identity?.Name ?? "ADMIN",
                    UploadedByUserId = GetUserId(user) > 0 ? GetUserId(user) : null,
                    AllowLocalFallback = true
                }, ct);

                uploadedPdfId = media.Id;
                uploadedPdfName = media.OriginalFileName;
            }

            string formulaJson = JsonSerializer.Serialize(formula, JsonOptions);
            long uid = GetUserId(user);
            string updatedBy = user.Identity?.Name ?? "ADMIN";
            var nowUtc = DateTime.UtcNow;
            long savedEntityId = 0;
            long? finalPdfId = null;
            string? finalPdfName = null;

            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var tx = await _context.Database.BeginTransactionAsync(ct);

                var existing = await _context.AttendanceFormulaConfigs
                    .Include(c => c.ReferencePdfFile)
                    .FirstOrDefaultAsync(c => c.AcademicYearId == academicYearId
                                           && c.Semester == normalizedSem
                                           && c.ScopeType == AttendanceFormulaScopeType.ParishSample
                                           && c.ClassId == null, ct);

                if (existing == null)
                {
                    existing = new AttendanceFormulaConfig
                    {
                        AcademicYearId = academicYearId,
                        Semester = normalizedSem,
                        ClassId = null,
                        ScopeType = AttendanceFormulaScopeType.ParishSample,
                        FormulaJson = formulaJson,
                        ReferencePdfFileId = uploadedPdfId,
                        UpdatedByUserId = uid > 0 ? uid : null,
                        UpdatedBy = updatedBy,
                        CreatedAt = nowUtc,
                        UpdatedAt = nowUtc
                    };
                    _context.AttendanceFormulaConfigs.Add(existing);
                    await _context.SaveChangesAsync(ct);
                    savedEntityId = existing.Id;
                    finalPdfId = uploadedPdfId;
                    finalPdfName = uploadedPdfName;
                }
                else
                {
                    existing.FormulaJson = formulaJson;
                    if (uploadedPdfId.HasValue)
                    {
                        existing.ReferencePdfFileId = uploadedPdfId.Value;
                        finalPdfId = uploadedPdfId.Value;
                        finalPdfName = uploadedPdfName;
                    }
                    else
                    {
                        finalPdfId = existing.ReferencePdfFileId;
                        finalPdfName = existing.ReferencePdfFile?.OriginalFileName;
                    }

                    existing.UpdatedByUserId = uid > 0 ? uid : null;
                    existing.UpdatedBy = updatedBy;
                    existing.UpdatedAt = nowUtc;
                    await _context.SaveChangesAsync(ct);
                    savedEntityId = existing.Id;
                }

                // Cập nhật EntityId liên kết ngược trên CloudMediaFiles để tiện tra soát
                if (uploadedPdfId.HasValue && savedEntityId > 0)
                {
                    var mediaRow = await _context.CloudMediaFiles.FirstOrDefaultAsync(m => m.Id == uploadedPdfId.Value, ct);
                    if (mediaRow != null)
                    {
                        mediaRow.EntityId = savedEntityId;
                        mediaRow.UpdatedAt = nowUtc;
                        await _context.SaveChangesAsync(ct);
                    }
                }

                await tx.CommitAsync(ct);
            });

            _logger.LogInformation(
                "[FEAT-ATT-SAMPLE] Saved PARISH_SAMPLE for YearId={YearId}, Semester={Semester}, PdfFileId={PdfId}, By={User}",
                academicYearId, normalizedSem, finalPdfId, updatedBy);

            var data = new ParishSampleConfigResponseDto
            {
                AcademicYearId = academicYearId,
                Semester = normalizedSem,
                Exists = true,
                Formula = formula,
                ReferencePdfFileId = finalPdfId,
                ReferencePdfFileName = finalPdfName,
                ReferencePdfUrl = finalPdfId.HasValue ? $"/media/{finalPdfId.Value}" : null,
                UpdatedAt = nowUtc,
                UpdatedBy = updatedBy
            };

            return (true, StatusCodes.Status200OK, "Đã lưu Mẫu công thức chuẩn toàn Giáo xứ thành công!", data);
        }

        public async Task<(bool Success, int StatusCode, string Message, AttendanceFormulaSourceInfoDto? Source)> SaveClassCustomAsync(
            ClaimsPrincipal user,
            int academicYearId,
            int semester,
            int classId,
            AttendanceHybridFormulaDto formula)
        {
            if (classId <= 0 || academicYearId <= 0)
            {
                return (false, StatusCodes.Status400BadRequest, "Thông tin lớp học hoặc niên khóa không hợp lệ.", null);
            }

            if (!await IsHeadTeacherOfClassAsync(user, classId, academicYearId))
            {
                return (false, StatusCodes.Status403Forbidden, "Chỉ GLV Chủ nhiệm (HEAD) của lớp mới được phép tùy chỉnh công thức riêng cho lớp này.", null);
            }

            var targetClass = await _context.Classes
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == classId && c.AcademicYearId == academicYearId);

            if (targetClass == null)
            {
                return (false, StatusCodes.Status404NotFound, "Không tìm thấy lớp học.", null);
            }

            if (targetClass.IsGradeLocked)
            {
                return (false, StatusCodes.Status403Forbidden, "Sổ điểm lớp này đã bị khóa, không thể thay đổi công thức chấm điểm.", null);
            }

            int normalizedSem = semester == 2 ? 2 : 1;
            var (valid, err, _) = AttendanceHybridFormulaEngine.ValidateFormula(formula);
            if (!valid)
            {
                return (false, StatusCodes.Status400BadRequest, err ?? "Công thức tùy chỉnh không hợp lệ.", null);
            }

            string formulaJson = JsonSerializer.Serialize(formula, JsonOptions);
            long uid = GetUserId(user);
            string updatedBy = user.Identity?.Name ?? "GLV";
            var nowUtc = DateTime.UtcNow;

            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var tx = await _context.Database.BeginTransactionAsync();

                var existing = await _context.AttendanceFormulaConfigs
                    .FirstOrDefaultAsync(c => c.AcademicYearId == academicYearId
                                           && c.Semester == normalizedSem
                                           && c.ScopeType == AttendanceFormulaScopeType.ClassCustom
                                           && c.ClassId == classId);

                if (existing == null)
                {
                    _context.AttendanceFormulaConfigs.Add(new AttendanceFormulaConfig
                    {
                        AcademicYearId = academicYearId,
                        Semester = normalizedSem,
                        ClassId = classId,
                        ScopeType = AttendanceFormulaScopeType.ClassCustom,
                        FormulaJson = formulaJson,
                        ReferencePdfFileId = null,
                        UpdatedByUserId = uid > 0 ? uid : null,
                        UpdatedBy = updatedBy,
                        CreatedAt = nowUtc,
                        UpdatedAt = nowUtc
                    });
                }
                else
                {
                    existing.FormulaJson = formulaJson;
                    existing.UpdatedByUserId = uid > 0 ? uid : null;
                    existing.UpdatedBy = updatedBy;
                    existing.UpdatedAt = nowUtc;
                }

                await _context.SaveChangesAsync();
                await tx.CommitAsync();
            });

            var (_, source) = await GetEffectiveConfigAsync(
                academicYearId, normalizedSem, classId, targetClass.Name, targetClass.GradeLevel,
                formula.AttendanceColumnWeight, user, targetClass.IsGradeLocked);

            return (true, StatusCodes.Status200OK, "Đã lưu công thức tùy chỉnh riêng cho lớp thành công (không ảnh hưởng mẫu chuẩn Giáo xứ).", source);
        }

        public async Task<(bool Success, int StatusCode, string Message, AttendanceHybridFormulaDto? Formula, AttendanceFormulaSourceInfoDto? Source)> ResetClassToParishSampleAsync(
            ClaimsPrincipal user,
            int academicYearId,
            int semester,
            int classId)
        {
            if (classId <= 0 || academicYearId <= 0)
            {
                return (false, StatusCodes.Status400BadRequest, "Thông tin lớp học không hợp lệ.", null, null);
            }

            if (!await IsHeadTeacherOfClassAsync(user, classId, academicYearId))
            {
                return (false, StatusCodes.Status403Forbidden, "Chỉ GLV Chủ nhiệm (HEAD) của lớp mới được phép khôi phục công thức về mẫu chuẩn.", null, null);
            }

            var targetClass = await _context.Classes
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == classId && c.AcademicYearId == academicYearId);

            if (targetClass == null)
            {
                return (false, StatusCodes.Status404NotFound, "Không tìm thấy lớp học.", null, null);
            }

            if (targetClass.IsGradeLocked)
            {
                return (false, StatusCodes.Status403Forbidden, "Sổ điểm lớp này đã bị khóa, không thể khôi phục công thức.", null, null);
            }

            int normalizedSem = semester == 2 ? 2 : 1;

            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var tx = await _context.Database.BeginTransactionAsync();

                var customRows = await _context.AttendanceFormulaConfigs
                    .Where(c => c.AcademicYearId == academicYearId
                             && c.Semester == normalizedSem
                             && c.ScopeType == AttendanceFormulaScopeType.ClassCustom
                             && c.ClassId == classId)
                    .ToListAsync();

                if (customRows.Count > 0)
                {
                    _context.AttendanceFormulaConfigs.RemoveRange(customRows);
                }

                // Đồng bộ xóa FormulaJson cũ trong AttendanceGradingConfigs (giữ nguyên FromDate/ToDate của lớp)
                var gradingCfg = await _context.AttendanceGradingConfigs
                    .FirstOrDefaultAsync(c => c.AcademicYearId == academicYearId
                                           && c.ClassRoomId == classId
                                           && c.Semester == normalizedSem);
                if (gradingCfg != null)
                {
                    gradingCfg.FormulaJson = "{}";
                    gradingCfg.UpdatedAt = DateTime.UtcNow;
                }

                await _context.SaveChangesAsync();
                await tx.CommitAsync();
            });

            var (restoredFormula, source) = await GetEffectiveConfigAsync(
                academicYearId, normalizedSem, classId, targetClass.Name, targetClass.GradeLevel,
                2, user, targetClass.IsGradeLocked);

            return (true, StatusCodes.Status200OK, "Đã khôi phục công thức lớp về Mẫu chuẩn toàn Giáo xứ!", restoredFormula, source);
        }

        private static async Task<string?> ValidatePdfFileAsync(IFormFile file, CancellationToken ct)
        {
            if (file.Length <= 0)
            {
                return "File PDF tải lên đang trống.";
            }

            if (file.Length > MaxPdfSizeBytes)
            {
                return "File PDF vượt quá dung lượng tối đa cho phép (15 MB).";
            }

            var ext = Path.GetExtension(file.FileName ?? string.Empty);
            if (!string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
            {
                return "Chỉ chấp nhận tệp định dạng PDF (.pdf).";
            }

            var contentType = file.ContentType ?? string.Empty;
            if (!string.Equals(contentType, "application/pdf", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(contentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
            {
                return "Loại nội dung tệp không phải PDF hợp lệ.";
            }

            byte[] header = new byte[5];
            await using var stream = file.OpenReadStream();
            int read = await stream.ReadAsync(header.AsMemory(0, 5), ct);
            if (read < 5 || !header.AsSpan().SequenceEqual(PdfMagicBytes))
            {
                return "Nội dung tệp không đúng chữ ký PDF (%PDF-).";
            }

            return null;
        }

        private static AttendanceHybridFormulaDto? TryDeserializeFormula(string? json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Trim() == "{}") return null;
            try
            {
                var parsed = JsonSerializer.Deserialize<AttendanceHybridFormulaDto>(json, JsonOptions);
                if (parsed == null) return null;

                if (string.Equals(parsed.FormulaMode, AttendanceFormulaModes.ParishStandard, StringComparison.OrdinalIgnoreCase)
                    && parsed.ParishRule != null)
                {
                    return parsed;
                }

                if (parsed.Criteria != null && parsed.Criteria.Count > 0)
                {
                    parsed.FormulaMode = AttendanceFormulaModes.HybridLegacy;
                    return parsed;
                }

                return null;
            }
            catch
            {
                return null;
            }
        }
    }
}
