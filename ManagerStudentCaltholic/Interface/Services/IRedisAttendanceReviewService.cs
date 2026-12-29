using ManagerStudentCaltholic.Models.DTOs;

namespace ManagerStudentCaltholic.Interface.Services
{
    /// <summary>
    /// FEAT-P6-02 (TASK-ATT-04): Quản lý bộ đệm Redis chuyên biệt cho màn hình Xem xét & Gợi ý điểm Chuyên cần.
    /// Sử dụng 2 namespace hoàn toàn cô lập khỏi ATT:* (TTL cứng 12 giờ):
    ///   - dryrun:score:{academic_year_id}:{semester}:{class_id}:{user_id}:{student_id} & dryrun:meta:...
    ///   - draft:attendance_score:{academic_year_id}:{semester}:{class_id}:{user_id}:{student_id}
    /// </summary>
    public interface IRedisAttendanceReviewService
    {
        Task SaveReviewItemAsync(RedisAttendanceReviewItemDto item, bool isDryRun, CancellationToken cancellationToken = default);

        Task SaveReviewItemsBatchAsync(IEnumerable<RedisAttendanceReviewItemDto> items, bool isDryRun, CancellationToken cancellationToken = default);

        Task<List<RedisAttendanceReviewItemDto>> GetReviewQueueAsync(
            int academicYearId,
            int semester,
            int classId,
            long userId,
            bool isDryRun,
            CancellationToken cancellationToken = default);

        Task RemoveReviewItemAsync(
            int academicYearId,
            int semester,
            int classId,
            long userId,
            long studentId,
            bool isDryRun,
            CancellationToken cancellationToken = default);

        Task<int> ClearSessionAsync(
            int academicYearId,
            int semester,
            int classId,
            long userId,
            bool isDryRun,
            CancellationToken cancellationToken = default);

        Task SaveDryRunMetaAsync(RedisDryRunMetaDto meta, CancellationToken cancellationToken = default);

        Task<RedisDryRunMetaDto?> GetDryRunMetaAsync(
            int academicYearId,
            int semester,
            int classId,
            long userId,
            CancellationToken cancellationToken = default);
    }
}
