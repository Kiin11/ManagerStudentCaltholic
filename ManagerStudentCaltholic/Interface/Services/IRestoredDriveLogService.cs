using ManagerStudentCaltholic.Models.ViewModels;

namespace ManagerStudentCaltholic.Interface.Services
{
    public interface IRestoredDriveLogService
    {
        TimeSpan RetentionDuration { get; }

        Task<(bool Success, string Message, RestoredDriveLogItemDto? Item)> RestoreFromDriveAsync(
            long cloudMediaFileId,
            string? restoredBy,
            CancellationToken ct = default);

        List<RestoredDriveLogItemDto> GetActiveRestoredLogs();

        bool TryGetRestoredLogPath(
            string? fileName,
            out string fullPath,
            out RestoredDriveLogItemDto? item);

        bool DeleteRestoredLog(string? fileName);

        int CleanupExpiredLogs();

        (int Count, double TotalSizeMb) GetStorageSummary();
    }
}
