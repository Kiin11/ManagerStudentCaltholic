using ManagerStudentCaltholic.Models.DTOs;

namespace ManagerStudentCaltholic.Interface.Services
{
    public interface IInAppPopupService
    {
        Task<CachedPopupConfigDto> GetCachedActivePopupsAsync(CancellationToken ct = default);

        Task<ActivePopupViewDto?> GetActivePopupForRequestAsync(
            bool isInternalStaff,
            bool isPublicLookupPage,
            CancellationToken ct = default);

        Task<List<ActivePopupViewDto>> GetActivePopupsForRequestAsync(
            bool isInternalStaff,
            bool isPublicLookupPage,
            CancellationToken ct = default);

        ResolvedBackgroundResult ResolveBackground(CachedPopupItemDto popup, DateTime vietnamNow);

        Task InvalidateCacheAsync(CancellationToken ct = default);
    }
}
