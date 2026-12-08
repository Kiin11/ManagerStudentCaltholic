using System.Security.Claims;
using ManagerStudentCaltholic.Models.DTOs;

namespace ManagerStudentCaltholic.Interface.Services
{
    public interface IAttendanceScoreReviewService
    {
        Task<bool> CanAccessPageAsync(ClaimsPrincipal user);

        Task<bool> CanAccessClassAsync(ClaimsPrincipal user, int classId, int academicYearId);

        Task<List<AttendanceReviewClassOptionDto>> GetAllowedClassesAsync(ClaimsPrincipal user, int academicYearId);

        Task<(bool Success, string? ErrorMessage, AttendanceReviewPageViewModel? Model)> BuildPageViewModelAsync(
            ClaimsPrincipal user,
            int? classId,
            int semester);

        Task<(bool Success, int StatusCode, string? ErrorMessage, AttendanceReviewInitResponseDto? Data)> GetInitialStateAsync(
            ClaimsPrincipal user,
            int classId,
            int semester,
            bool? requestedDryRun);

        Task<(bool Success, int StatusCode, string Message, int? AttendanceColumnId, int WeightFactor, bool IsAssumedWeight)> EnsureAttendanceColumnAsync(
            ClaimsPrincipal user,
            EnsureAttendanceColumnRequestDto request);

        Task<(bool Success, int StatusCode, string Message, List<string> Warnings)> SaveTimeWindowAndFormulaAsync(
            ClaimsPrincipal user,
            SaveTimeWindowAndFormulaRequestDto request);

        Task<(bool Success, int StatusCode, string? ErrorMessage, AttendanceStudentsQueryResponseDto? Data)> GetStudentsWithStatsAsync(
            ClaimsPrincipal user,
            int classId,
            int semester,
            DateTime fromDate,
            DateTime toDate,
            string? searchTerm,
            bool onlyMissing,
            bool isDryRun);

        Task<(bool Success, int StatusCode, string Message, RedisAttendanceReviewItemDto? SavedItem)> SaveSingleItemToQueueAsync(
            ClaimsPrincipal user,
            SaveReviewItemToRedisRequestDto request);

        Task<(bool Success, int StatusCode, string Message, List<RedisAttendanceReviewItemDto>? SavedItems)> BatchCalculateToQueueAsync(
            ClaimsPrincipal user,
            BatchDryRunToRedisRequestDto request);

        Task<(bool Success, int StatusCode, string Message)> RemoveItemFromQueueAsync(
            ClaimsPrincipal user,
            RemoveReviewItemRequestDto request);

        Task<(bool Success, int StatusCode, string Message)> EndDryRunAsync(
            ClaimsPrincipal user,
            EndDryRunRequestDto request);

        Task<(bool Success, int StatusCode, string Message, int CommittedCount)> CommitQueueToGradebookAsync(
            ClaimsPrincipal user,
            CommitAttendanceScoresRequestDto request,
            string ipAddress);
    }
}
