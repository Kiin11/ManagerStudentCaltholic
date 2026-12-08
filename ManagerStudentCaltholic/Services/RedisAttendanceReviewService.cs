using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using StackExchange.Redis;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// FEAT-P6-02 (TASK-ATT-04): Triển khai lưu trữ Redis đa ngữ cảnh (TTL cứng 12 giờ) với SCAN + DEL
    /// cho chế độ Dry-run và hàng đợi Draft Bước 4 -> Bước 5.
    /// Cô lập tuyệt đối khỏi mọi key ATT:* và thuật toán đồng bộ hệ thống.
    /// Tự động fallback sang ConcurrentDictionary có TTL 12h khi Redis không được cấu hình hoặc tạm gián đoạn.
    /// </summary>
    public class RedisAttendanceReviewService : IRedisAttendanceReviewService, IDisposable
    {
        public static readonly TimeSpan ReviewTtl = TimeSpan.FromHours(12);

        private readonly string? _redisConnectionString;
        private readonly ILogger<RedisAttendanceReviewService> _logger;
        private readonly object _connLock = new();
        private IConnectionMultiplexer? _multiplexer;
        private long _circuitOpenUntilTicks;
        private static readonly TimeSpan CircuitBreakDuration = TimeSpan.FromSeconds(30);

        // Fallback bộ nhớ cục bộ hoàn toàn cô lập (chỉ dùng khi không có Redis hoặc Redis ngắt kết nối)
        private readonly ConcurrentDictionary<string, (string Json, DateTime ExpiresAtUtc)> _fallbackStore = new(StringComparer.Ordinal);

        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public RedisAttendanceReviewService(
            IConfiguration configuration,
            ILogger<RedisAttendanceReviewService> logger)
        {
            _redisConnectionString = configuration.GetConnectionString("RedisConnection");
            _logger = logger;
        }

        public static string FormatSemesterToken(int semester) => semester == 2 ? "HK2" : "HK1";

        public static string BuildDryRunScoreKey(int academicYearId, int semester, int classId, long userId, long studentId) =>
            $"dryrun:score:{academicYearId}:{FormatSemesterToken(semester)}:{classId}:{userId}:{studentId}";

        public static string BuildDryRunScorePattern(int academicYearId, int semester, int classId, long userId) =>
            $"dryrun:score:{academicYearId}:{FormatSemesterToken(semester)}:{classId}:{userId}:*";

        public static string BuildDryRunMetaKey(int academicYearId, int semester, int classId, long userId) =>
            $"dryrun:meta:{academicYearId}:{FormatSemesterToken(semester)}:{classId}:{userId}";

        public static string BuildDraftScoreKey(int academicYearId, int semester, int classId, long userId, long studentId) =>
            $"draft:attendance_score:{academicYearId}:{FormatSemesterToken(semester)}:{classId}:{userId}:{studentId}";

        public static string BuildDraftScorePattern(int academicYearId, int semester, int classId, long userId) =>
            $"draft:attendance_score:{academicYearId}:{FormatSemesterToken(semester)}:{classId}:{userId}:*";

        private static string BuildScoreKey(int academicYearId, int semester, int classId, long userId, long studentId, bool isDryRun) =>
            isDryRun
                ? BuildDryRunScoreKey(academicYearId, semester, classId, userId, studentId)
                : BuildDraftScoreKey(academicYearId, semester, classId, userId, studentId);

        private static string BuildScorePattern(int academicYearId, int semester, int classId, long userId, bool isDryRun) =>
            isDryRun
                ? BuildDryRunScorePattern(academicYearId, semester, classId, userId)
                : BuildDraftScorePattern(academicYearId, semester, classId, userId);

        private bool IsCircuitOpen() => DateTime.UtcNow.Ticks < Interlocked.Read(ref _circuitOpenUntilTicks);

        private void TripCircuit() =>
            Interlocked.Exchange(ref _circuitOpenUntilTicks, DateTime.UtcNow.Add(CircuitBreakDuration).Ticks);

        private IConnectionMultiplexer? GetMultiplexer()
        {
            if (string.IsNullOrWhiteSpace(_redisConnectionString) || IsCircuitOpen())
            {
                return null;
            }

            if (_multiplexer != null && _multiplexer.IsConnected)
            {
                return _multiplexer;
            }

            lock (_connLock)
            {
                if (_multiplexer != null && _multiplexer.IsConnected)
                {
                    return _multiplexer;
                }

                try
                {
                    var options = ConfigurationOptions.Parse(_redisConnectionString);
                    options.AbortOnConnectFail = false;
                    options.ConnectTimeout = 2000;
                    options.SyncTimeout = 2000;
                    _multiplexer?.Dispose();
                    _multiplexer = ConnectionMultiplexer.Connect(options);
                    if (!_multiplexer.IsConnected)
                    {
                        TripCircuit();
                        return null;
                    }
                    return _multiplexer;
                }
                catch (Exception ex)
                {
                    TripCircuit();
                    _logger.LogWarning(ex, "[AttendanceReviewRedis] Không thể kết nối Redis, chuyển sang bộ nhớ đệm dự phòng (TTL 12h).");
                    return null;
                }
            }
        }

        public async Task SaveReviewItemAsync(RedisAttendanceReviewItemDto item, bool isDryRun, CancellationToken cancellationToken = default)
        {
            int semInt = string.Equals(item.Semester, "HK2", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            string key = BuildScoreKey(item.AcademicYearId, semInt, item.ClassId, item.UserId, item.StudentId, isDryRun);
            item.UpdatedAtUtc = DateTime.UtcNow;
            string json = JsonSerializer.Serialize(item, SerializerOptions);

            SaveToFallback(key, json);

            var mux = GetMultiplexer();
            if (mux == null) return;

            try
            {
                var db = mux.GetDatabase();
                await db.StringSetAsync(key, json, ReviewTtl);
            }
            catch (Exception ex)
            {
                TripCircuit();
                _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi ghi key {Key} lên Redis, đã giữ bản tạm trong Memory fallback.", key);
            }
        }

        public async Task SaveReviewItemsBatchAsync(IEnumerable<RedisAttendanceReviewItemDto> items, bool isDryRun, CancellationToken cancellationToken = default)
        {
            var itemList = items?.ToList() ?? new List<RedisAttendanceReviewItemDto>();
            if (itemList.Count == 0) return;

            var nowUtc = DateTime.UtcNow;
            var entries = new List<(string Key, string Json)>(itemList.Count);
            foreach (var item in itemList)
            {
                int semInt = string.Equals(item.Semester, "HK2", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
                string key = BuildScoreKey(item.AcademicYearId, semInt, item.ClassId, item.UserId, item.StudentId, isDryRun);
                item.UpdatedAtUtc = nowUtc;
                string json = JsonSerializer.Serialize(item, SerializerOptions);
                SaveToFallback(key, json);
                entries.Add((key, json));
            }

            var mux = GetMultiplexer();
            if (mux == null) return;

            try
            {
                var db = mux.GetDatabase();
                var batch = db.CreateBatch();
                var tasks = new List<Task<bool>>(entries.Count);
                foreach (var (key, json) in entries)
                {
                    tasks.Add(batch.StringSetAsync(key, json, ReviewTtl));
                }
                batch.Execute();
                await Task.WhenAll(tasks);
            }
            catch (Exception ex)
            {
                TripCircuit();
                _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi ghi Batch ({Count} items) lên Redis.", entries.Count);
            }
        }

        public async Task<List<RedisAttendanceReviewItemDto>> GetReviewQueueAsync(
            int academicYearId,
            int semester,
            int classId,
            long userId,
            bool isDryRun,
            CancellationToken cancellationToken = default)
        {
            string pattern = BuildScorePattern(academicYearId, semester, classId, userId, isDryRun);
            var mux = GetMultiplexer();

            if (mux != null)
            {
                try
                {
                    var db = mux.GetDatabase();
                    var keys = ScanKeys(mux, db.Database, pattern);
                    if (keys.Count == 0)
                    {
                        return new List<RedisAttendanceReviewItemDto>();
                    }

                    var values = await db.StringGetAsync(keys.ToArray());
                    var results = new List<RedisAttendanceReviewItemDto>(values.Length);
                    foreach (var val in values)
                    {
                        if (!val.HasValue) continue;
                        var parsed = JsonSerializer.Deserialize<RedisAttendanceReviewItemDto>(val.ToString(), SerializerOptions);
                        if (parsed != null)
                        {
                            results.Add(parsed);
                        }
                    }

                    return results.OrderBy(r => r.StudentCode).ThenBy(r => r.FullName).ToList();
                }
                catch (Exception ex)
                {
                    TripCircuit();
                    _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi SCAN đọc queue theo pattern {Pattern}, đọc fallback.", pattern);
                }
            }

            return ReadQueueFromFallback(pattern);
        }

        public async Task RemoveReviewItemAsync(
            int academicYearId,
            int semester,
            int classId,
            long userId,
            long studentId,
            bool isDryRun,
            CancellationToken cancellationToken = default)
        {
            string key = BuildScoreKey(academicYearId, semester, classId, userId, studentId, isDryRun);
            _fallbackStore.TryRemove(key, out _);

            var mux = GetMultiplexer();
            if (mux == null) return;

            try
            {
                var db = mux.GetDatabase();
                await db.KeyDeleteAsync(key);
            }
            catch (Exception ex)
            {
                TripCircuit();
                _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi xóa key {Key} trên Redis.", key);
            }
        }

        public async Task<int> ClearSessionAsync(
            int academicYearId,
            int semester,
            int classId,
            long userId,
            bool isDryRun,
            CancellationToken cancellationToken = default)
        {
            string pattern = BuildScorePattern(academicYearId, semester, classId, userId, isDryRun);
            string? metaKey = isDryRun ? BuildDryRunMetaKey(academicYearId, semester, classId, userId) : null;

            int removedFallback = RemovePatternFromFallback(pattern);
            if (metaKey != null && _fallbackStore.TryRemove(metaKey, out _))
            {
                removedFallback++;
            }

            var mux = GetMultiplexer();
            if (mux == null) return removedFallback;

            try
            {
                var db = mux.GetDatabase();
                var keysToDelete = ScanKeys(mux, db.Database, pattern);
                if (metaKey != null)
                {
                    keysToDelete.Add(metaKey);
                }

                if (keysToDelete.Count == 0)
                {
                    return 0;
                }

                long deleted = await db.KeyDeleteAsync(keysToDelete.ToArray());
                return (int)deleted;
            }
            catch (Exception ex)
            {
                TripCircuit();
                _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi dọn phiên {Pattern} trên Redis.", pattern);
                return removedFallback;
            }
        }

        public async Task SaveDryRunMetaAsync(RedisDryRunMetaDto meta, CancellationToken cancellationToken = default)
        {
            int semInt = string.Equals(meta.Semester, "HK2", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            string key = BuildDryRunMetaKey(meta.AcademicYearId, semInt, meta.ClassId, meta.UserId);
            meta.UpdatedAtUtc = DateTime.UtcNow;
            string json = JsonSerializer.Serialize(meta, SerializerOptions);

            SaveToFallback(key, json);

            var mux = GetMultiplexer();
            if (mux == null) return;

            try
            {
                var db = mux.GetDatabase();
                await db.StringSetAsync(key, json, ReviewTtl);
            }
            catch (Exception ex)
            {
                TripCircuit();
                _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi ghi meta key {Key} lên Redis.", key);
            }
        }

        public async Task<RedisDryRunMetaDto?> GetDryRunMetaAsync(
            int academicYearId,
            int semester,
            int classId,
            long userId,
            CancellationToken cancellationToken = default)
        {
            string key = BuildDryRunMetaKey(academicYearId, semester, classId, userId);

            var mux = GetMultiplexer();
            if (mux != null)
            {
                try
                {
                    var db = mux.GetDatabase();
                    var val = await db.StringGetAsync(key);
                    if (val.HasValue)
                    {
                        return JsonSerializer.Deserialize<RedisDryRunMetaDto>(val.ToString(), SerializerOptions);
                    }
                    return null;
                }
                catch (Exception ex)
                {
                    TripCircuit();
                    _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi đọc meta key {Key} từ Redis, đọc fallback.", key);
                }
            }

            if (_fallbackStore.TryGetValue(key, out var entry))
            {
                if (entry.ExpiresAtUtc > DateTime.UtcNow)
                {
                    return JsonSerializer.Deserialize<RedisDryRunMetaDto>(entry.Json, SerializerOptions);
                }
                _fallbackStore.TryRemove(key, out _);
            }

            return null;
        }

        /// <summary>
        /// Quét khóa bằng SCAN thông qua StackExchange.Redis IServer.Keys (không dùng KEYS * chặn Redis).
        /// </summary>
        private static List<RedisKey> ScanKeys(IConnectionMultiplexer mux, int database, string pattern)
        {
            var found = new HashSet<RedisKey>();
            foreach (var endpoint in mux.GetEndPoints())
            {
                var server = mux.GetServer(endpoint);
                if (!server.IsConnected || server.IsReplica) continue;

                foreach (var key in server.Keys(database: database, pattern: pattern, pageSize: 250))
                {
                    found.Add(key);
                }
            }
            return found.ToList();
        }

        private void SaveToFallback(string key, string json)
        {
            PurgeExpiredFallbackIfNeeded();
            _fallbackStore[key] = (json, DateTime.UtcNow.Add(ReviewTtl));
        }

        private List<RedisAttendanceReviewItemDto> ReadQueueFromFallback(string pattern)
        {
            string prefix = pattern.EndsWith('*') ? pattern[..^1] : pattern;
            var now = DateTime.UtcNow;
            var list = new List<RedisAttendanceReviewItemDto>();

            foreach (var kvp in _fallbackStore)
            {
                if (!kvp.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (kvp.Value.ExpiresAtUtc <= now)
                {
                    _fallbackStore.TryRemove(kvp.Key, out _);
                    continue;
                }

                var item = JsonSerializer.Deserialize<RedisAttendanceReviewItemDto>(kvp.Value.Json, SerializerOptions);
                if (item != null) list.Add(item);
            }

            return list.OrderBy(r => r.StudentCode).ThenBy(r => r.FullName).ToList();
        }

        private int RemovePatternFromFallback(string pattern)
        {
            string prefix = pattern.EndsWith('*') ? pattern[..^1] : pattern;
            int removed = 0;
            foreach (var key in _fallbackStore.Keys)
            {
                if (key.StartsWith(prefix, StringComparison.Ordinal) && _fallbackStore.TryRemove(key, out _))
                {
                    removed++;
                }
            }
            return removed;
        }

        private void PurgeExpiredFallbackIfNeeded()
        {
            if (_fallbackStore.Count < 500) return;
            var now = DateTime.UtcNow;
            foreach (var kvp in _fallbackStore)
            {
                if (kvp.Value.ExpiresAtUtc <= now)
                {
                    _fallbackStore.TryRemove(kvp.Key, out _);
                }
            }
        }

        public void Dispose()
        {
            _multiplexer?.Dispose();
        }
    }
}
