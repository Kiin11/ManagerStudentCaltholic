using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using StackExchange.Redis;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// FEAT-P6-02 (TASK-ATT-04 / PERF-09): Triển khai lưu trữ Redis đa ngữ cảnh (TTL cứng 12 giờ) bằng Redis Hash
    /// (HSET/HGETALL/HDEL) dùng chung IConnectionMultiplexer cho chế độ Dry-run và hàng đợi Draft Bước 4 -> Bước 5.
    /// Cô lập tuyệt đối khỏi mọi key ATT:* và thuật toán đồng bộ hệ thống.
    /// Tự động fallback sang ConcurrentDictionary có TTL 12h khi Redis không được cấu hình hoặc tạm gián đoạn.
    /// </summary>
    public class RedisAttendanceReviewService : IRedisAttendanceReviewService, IDisposable
    {
        public static readonly TimeSpan ReviewTtl = TimeSpan.FromHours(12);

        private readonly string? _redisConnectionString;
        private readonly ILogger<RedisAttendanceReviewService> _logger;
        private readonly object _connLock = new();
        private readonly bool _ownsMultiplexer;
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
            ILogger<RedisAttendanceReviewService> logger,
            IConnectionMultiplexer? sharedMultiplexer = null)
        {
            _redisConnectionString = configuration.GetConnectionString("RedisConnection");
            _logger = logger;
            if (sharedMultiplexer != null)
            {
                _multiplexer = sharedMultiplexer;
                _ownsMultiplexer = false;
            }
            else
            {
                _ownsMultiplexer = true;
            }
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

        public static string BuildDryRunHashKey(int academicYearId, int semester, int classId, long userId) =>
            $"dryrun:score_hash:{academicYearId}:{FormatSemesterToken(semester)}:{classId}:{userId}";

        public static string BuildDraftHashKey(int academicYearId, int semester, int classId, long userId) =>
            $"draft:attendance_score_hash:{academicYearId}:{FormatSemesterToken(semester)}:{classId}:{userId}";

        private static string BuildScoreHashKey(int academicYearId, int semester, int classId, long userId, bool isDryRun) =>
            isDryRun
                ? BuildDryRunHashKey(academicYearId, semester, classId, userId)
                : BuildDraftHashKey(academicYearId, semester, classId, userId);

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
            if (IsCircuitOpen())
            {
                return null;
            }

            if (!_ownsMultiplexer)
            {
                return _multiplexer != null && _multiplexer.IsConnected ? _multiplexer : null;
            }

            if (string.IsNullOrWhiteSpace(_redisConnectionString))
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
            string hashKey = BuildScoreHashKey(item.AcademicYearId, semInt, item.ClassId, item.UserId, isDryRun);
            string field = item.StudentId.ToString(CultureInfo.InvariantCulture);
            item.UpdatedAtUtc = DateTime.UtcNow;
            string json = JsonSerializer.Serialize(item, SerializerOptions);

            var mux = GetMultiplexer();
            if (mux == null)
            {
                SaveToFallback(key, json);
                return;
            }

            try
            {
                var db = mux.GetDatabase();
                var batch = db.CreateBatch();
                var setTask = batch.HashSetAsync(hashKey, field, json);
                var expireTask = batch.KeyExpireAsync(hashKey, ReviewTtl);
                batch.Execute();
                await Task.WhenAll(setTask, expireTask);
            }
            catch (Exception ex)
            {
                TripCircuit();
                SaveToFallback(key, json);
                _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi ghi hash {HashKey} (field {Field}) lên Redis, đã giữ bản tạm trong Memory fallback.", hashKey, field);
            }
        }

        public async Task SaveReviewItemsBatchAsync(IEnumerable<RedisAttendanceReviewItemDto> items, bool isDryRun, CancellationToken cancellationToken = default)
        {
            var itemList = items?.ToList() ?? new List<RedisAttendanceReviewItemDto>();
            if (itemList.Count == 0) return;

            var nowUtc = DateTime.UtcNow;
            var groupedEntries = new Dictionary<string, List<HashEntry>>(StringComparer.Ordinal);
            var fallbackItems = new List<(string Key, string Json)>(itemList.Count);
            foreach (var item in itemList)
            {
                int semInt = string.Equals(item.Semester, "HK2", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
                string key = BuildScoreKey(item.AcademicYearId, semInt, item.ClassId, item.UserId, item.StudentId, isDryRun);
                string hashKey = BuildScoreHashKey(item.AcademicYearId, semInt, item.ClassId, item.UserId, isDryRun);
                string field = item.StudentId.ToString(CultureInfo.InvariantCulture);
                item.UpdatedAtUtc = nowUtc;
                string json = JsonSerializer.Serialize(item, SerializerOptions);
                fallbackItems.Add((key, json));

                if (!groupedEntries.TryGetValue(hashKey, out var bucket))
                {
                    bucket = new List<HashEntry>();
                    groupedEntries[hashKey] = bucket;
                }
                bucket.Add(new HashEntry(field, json));
            }

            var mux = GetMultiplexer();
            if (mux == null)
            {
                foreach (var (key, json) in fallbackItems) SaveToFallback(key, json);
                return;
            }

            try
            {
                var db = mux.GetDatabase();
                var batch = db.CreateBatch();
                var tasks = new List<Task>(groupedEntries.Count * 2);
                foreach (var (hashKey, entries) in groupedEntries)
                {
                    tasks.Add(batch.HashSetAsync(hashKey, entries.ToArray()));
                    tasks.Add(batch.KeyExpireAsync(hashKey, ReviewTtl));
                }
                batch.Execute();
                await Task.WhenAll(tasks);
            }
            catch (Exception ex)
            {
                TripCircuit();
                foreach (var (key, json) in fallbackItems) SaveToFallback(key, json);
                _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi ghi Batch Hash ({Count} items) lên Redis.", itemList.Count);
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
            string hashKey = BuildScoreHashKey(academicYearId, semester, classId, userId, isDryRun);
            var mux = GetMultiplexer();

            if (mux != null)
            {
                try
                {
                    var db = mux.GetDatabase();
                    var entries = await db.HashGetAllAsync(hashKey);
                    if (entries.Length == 0)
                    {
                        return new List<RedisAttendanceReviewItemDto>();
                    }

                    var results = new List<RedisAttendanceReviewItemDto>(entries.Length);
                    foreach (var entry in entries)
                    {
                        if (!entry.Value.HasValue) continue;
                        var parsed = JsonSerializer.Deserialize<RedisAttendanceReviewItemDto>(entry.Value.ToString(), SerializerOptions);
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
                    _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi HGETALL đọc queue tại {HashKey}, đọc fallback.", hashKey);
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
            string hashKey = BuildScoreHashKey(academicYearId, semester, classId, userId, isDryRun);
            string field = studentId.ToString(CultureInfo.InvariantCulture);
            _fallbackStore.TryRemove(key, out _);

            var mux = GetMultiplexer();
            if (mux == null) return;

            try
            {
                var db = mux.GetDatabase();
                await db.HashDeleteAsync(hashKey, field);
            }
            catch (Exception ex)
            {
                TripCircuit();
                _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi HDEL {HashKey} (field {Field}) trên Redis.", hashKey, field);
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
            string hashKey = BuildScoreHashKey(academicYearId, semester, classId, userId, isDryRun);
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
                var keysToDelete = metaKey != null
                    ? new RedisKey[] { hashKey, metaKey }
                    : new RedisKey[] { hashKey };

                long deleted = await db.KeyDeleteAsync(keysToDelete);
                return (int)deleted;
            }
            catch (Exception ex)
            {
                TripCircuit();
                _logger.LogWarning(ex, "[AttendanceReviewRedis] Lỗi dọn phiên {HashKey} trên Redis.", hashKey);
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
            if (_fallbackStore.Count < 64) return;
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
            if (_ownsMultiplexer)
            {
                _multiplexer?.Dispose();
            }
        }
    }
}
