using System.Security.Claims;
using ManagerStudentCaltholic.Models.DTOs;
using Microsoft.AspNetCore.Http;

namespace ManagerStudentCaltholic.Interface.Services
{
    public interface IAttendanceFormulaConfigService
    {
        Task<(AttendanceHybridFormulaDto Formula, AttendanceFormulaSourceInfoDto Source)> GetEffectiveConfigAsync(
            int academicYearId,
            int semester,
            int classId,
            string? className,
            string? gradeLevel,
            int attendanceWeight,
            ClaimsPrincipal user,
            bool isGradeLocked,
            AttendanceGradingConfigFallbackDto? legacyFallback = null);

        Task<ParishSampleConfigResponseDto> GetParishSampleAsync(int academicYearId, int semester);

        Task<(bool Success, int StatusCode, string Message, ParishSampleConfigResponseDto? Data)> SaveParishSampleAsync(
            ClaimsPrincipal user,
            int academicYearId,
            int semester,
            AttendanceHybridFormulaDto formula,
            IFormFile? pdfFile,
            CancellationToken ct = default);

        Task<(bool Success, int StatusCode, string Message, AttendanceFormulaSourceInfoDto? Source)> SaveClassCustomAsync(
            ClaimsPrincipal user,
            int academicYearId,
            int semester,
            int classId,
            AttendanceHybridFormulaDto formula);

        Task<(bool Success, int StatusCode, string Message, AttendanceHybridFormulaDto? Formula, AttendanceFormulaSourceInfoDto? Source)> ResetClassToParishSampleAsync(
            ClaimsPrincipal user,
            int academicYearId,
            int semester,
            int classId);
    }

    public sealed class AttendanceGradingConfigFallbackDto
    {
        public string? FormulaJson { get; init; }
        public DateTime? UpdatedAt { get; init; }
        public string? UpdatedBy { get; init; }
    }
}
