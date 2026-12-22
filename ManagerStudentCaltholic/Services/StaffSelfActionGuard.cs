using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using Microsoft.EntityFrameworkCore;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// Ngăn chặn tài khoản GLV (đặc biệt GLV Dự Bị có LinkedStudentId) tự điểm danh hoặc tự chấm điểm chính mình.
    /// </summary>
    public static class StaffSelfActionGuard
    {
        private sealed class CachedLinkedStudentId
        {
            public long? LinkedStudentId { get; set; }
        }

        public static async Task<long?> GetLinkedStudentIdAsync(
            ParishDbContext context,
            long userId,
            CancellationToken cancellationToken = default)
        {
            if (userId <= 0)
                return null;

            return await context.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.LinkedStudentId ?? u.StudentId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public static async Task<long?> GetLinkedStudentIdAsync(
            ParishDbContext context,
            ICacheService? cacheService,
            long userId,
            CancellationToken cancellationToken = default)
        {
            if (userId <= 0)
                return null;

            if (cacheService == null)
                return await GetLinkedStudentIdAsync(context, userId, cancellationToken);

            var cacheKey = CacheKeys.UserLinkedStudent(userId);
            var cached = await cacheService.GetAsync<CachedLinkedStudentId>(cacheKey, cancellationToken);
            if (cached != null)
                return cached.LinkedStudentId;

            var linkedStudentId = await GetLinkedStudentIdAsync(context, userId, cancellationToken);
            await cacheService.SetAsync(
                cacheKey,
                new CachedLinkedStudentId { LinkedStudentId = linkedStudentId },
                TimeSpan.FromMinutes(10),
                cancellationToken);

            return linkedStudentId;
        }

        public static bool IsSelfStudentAction(long? linkedStudentId, long targetStudentId)
        {
            return linkedStudentId.HasValue && linkedStudentId.Value > 0 && linkedStudentId.Value == targetStudentId;
        }
    }
}
