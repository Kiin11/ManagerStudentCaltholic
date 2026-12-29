using System.Text.Json;
using System.Text.Json.Serialization;
using ManagerStudentCaltholic.Interface.Services;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using StackExchange.Redis;

namespace ManagerStudentCaltholic.Services
{
    public class RedisCacheService : ICacheService
    {
        private readonly IDistributedCache _distributedCache;
        private readonly IMemoryCache _memoryFallback;
        private readonly IConnectionMultiplexer? _redisMultiplexer;
        private readonly string _instanceName;
        private readonly ILogger<RedisCacheService> _logger;
        private readonly TimeSpan _defaultExpiration;
        private readonly bool _isBackedByRedis;
        private static readonly TimeSpan CircuitBreakDuration = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan MaxMemoryFallbackTtl = TimeSpan.FromMinutes(3);
        private static long _circuitOpenUntilTicks = 0;

        private static TimeSpan CapFallbackTtl(TimeSpan ttl) =>
            ttl <= MaxMemoryFallbackTtl ? ttl : MaxMemoryFallbackTtl;

        public bool IsRedisAvailable => _isBackedByRedis && !IsRedisCircuitOpen();

        private static bool IsRedisCircuitOpen() =>
            DateTime.UtcNow.Ticks < Interlocked.Read(ref _circuitOpenUntilTicks);

        private static void TripRedisCircuit() =>
            Interlocked.Exchange(ref _circuitOpenUntilTicks, DateTime.UtcNow.Add(CircuitBreakDuration).Ticks);

        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            ReferenceHandler = ReferenceHandler.IgnoreCycles,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public RedisCacheService(
            IDistributedCache distributedCache,
            IMemoryCache memoryFallback,
            IConfiguration configuration,
            ILogger<RedisCacheService> logger,
            IConnectionMultiplexer? redisMultiplexer = null)
        {
            _distributedCache = distributedCache;
            _memoryFallback = memoryFallback;
            _redisMultiplexer = redisMultiplexer;
            _instanceName = configuration["CacheSettings:InstanceName"] ?? "ParishQLGL:";
            _logger = logger;
            _isBackedByRedis = distributedCache is not MemoryDistributedCache;

            int defaultMinutes = int.TryParse(configuration["CacheSettings:DefaultExpirationMinutes"], out int m) ? m : 60;
            _defaultExpiration = TimeSpan.FromMinutes(defaultMinutes);
        }

        public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
        {
            if (IsRedisCircuitOpen())
            {
                return _memoryFallback.TryGetValue(key, out T? fallbackCached) ? fallbackCached : default;
            }

            try
            {
                // Performance Optimization: Read UTF-8 bytes directly (avoids UTF-16 string LOH allocation on large class sheets)
                var cachedBytes = await _distributedCache.GetAsync(key, cancellationToken);
                if (cachedBytes is { Length: > 0 })
                {
                    return JsonSerializer.Deserialize<T>(cachedBytes, SerializerOptions);
                }
            }
            catch (Exception ex)
            {
                TripRedisCircuit();
                _logger.LogWarning(ex, "[RedisCache] Không thể đọc khóa {Key} từ Redis, chuyển sang đọc từ MemoryCache dự phòng.", key);
                if (_memoryFallback.TryGetValue(key, out T? fallbackVal))
                {
                    return fallbackVal;
                }
            }

            return default;
        }

        public async Task<Dictionary<string, T?>> GetManyAsync<T>(IEnumerable<string> keys, CancellationToken cancellationToken = default)
        {
            var result = new Dictionary<string, T?>(StringComparer.Ordinal);
            if (keys == null)
            {
                return result;
            }

            var keyList = keys
                .Where(k => !string.IsNullOrEmpty(k))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (keyList.Count == 0)
            {
                return result;
            }

            if (IsRedisCircuitOpen())
            {
                foreach (var key in keyList)
                {
                    result[key] = _memoryFallback.TryGetValue(key, out T? fallbackCached) ? fallbackCached : default;
                }
                return result;
            }

            if (_isBackedByRedis && _redisMultiplexer != null && _redisMultiplexer.IsConnected)
            {
                try
                {
                    var db = _redisMultiplexer.GetDatabase();
                    var batch = db.CreateBatch();
                    var tasks = new List<(string Key, Task<RedisValue> Task)>(keyList.Count);
                    foreach (var key in keyList)
                    {
                        tasks.Add((key, batch.HashGetAsync($"{_instanceName}{key}", "data")));
                    }
                    batch.Execute();
                    await Task.WhenAll(tasks.Select(t => t.Task));

                    foreach (var (key, task) in tasks)
                    {
                        var val = task.Result;
                        if (val.HasValue && !val.IsNullOrEmpty)
                        {
                            byte[] rawBytes = (byte[])val!;
                            result[key] = JsonSerializer.Deserialize<T>(rawBytes, SerializerOptions);
                        }
                        else
                        {
                            result[key] = default;
                        }
                    }

                    return result;
                }
                catch (Exception ex)
                {
                    TripRedisCircuit();
                    _logger.LogWarning(ex, "[RedisCache] Không thể đọc batch {Count} khóa từ Redis, chuyển sang đọc từ MemoryCache dự phòng.", keyList.Count);
                    foreach (var key in keyList)
                    {
                        result[key] = _memoryFallback.TryGetValue(key, out T? fallbackVal) ? fallbackVal : default;
                    }
                    return result;
                }
            }

            var fallbackTasks = keyList.Select(async key => (Key: key, Value: await GetAsync<T>(key, cancellationToken))).ToList();
            var pairs = await Task.WhenAll(fallbackTasks);
            foreach (var (key, value) in pairs)
            {
                result[key] = value;
            }
            return result;
        }

        public async Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
        {
            var ttl = expiration ?? _defaultExpiration;

            if (IsRedisCircuitOpen())
            {
                _memoryFallback.Set(key, value, CapFallbackTtl(ttl));
                return;
            }

            try
            {
                // Performance Optimization: Serialize directly to UTF-8 bytes (eliminates intermediate UTF-16 string allocation)
                var serializedBytes = JsonSerializer.SerializeToUtf8Bytes(value, SerializerOptions);
                var options = new DistributedCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = ttl
                };
                await _distributedCache.SetAsync(key, serializedBytes, options, cancellationToken);
            }
            catch (Exception ex)
            {
                TripRedisCircuit();
                _memoryFallback.Set(key, value, CapFallbackTtl(ttl));
                _logger.LogWarning(ex, "[RedisCache] Không thể ghi khóa {Key} lên Redis, đã lưu tạm trên MemoryCache.", key);
            }
        }

        public async Task<T> GetOrSetAsync<T>(
            string key,
            Func<Task<T>> factory,
            TimeSpan? expiration = null,
            CancellationToken cancellationToken = default)
        {
            var cached = await GetAsync<T>(key, cancellationToken);
            if (cached != null)
            {
                return cached;
            }

            var freshData = await factory();
            if (freshData != null)
            {
                await SetAsync(key, freshData, expiration, cancellationToken);
            }

            return freshData;
        }

        public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
        {
            _memoryFallback.Remove(key);
            if (IsRedisCircuitOpen())
            {
                return;
            }

            try
            {
                await _distributedCache.RemoveAsync(key, cancellationToken);
            }
            catch (Exception ex)
            {
                TripRedisCircuit();
                _logger.LogWarning(ex, "[RedisCache] Lỗi khi xóa khóa {Key} trên Redis.", key);
            }
        }

        public async Task InvalidateAcademicYearsCacheAsync(CancellationToken cancellationToken = default)
        {
            await RemoveAsync(CacheKeys.AllAcademicYears, cancellationToken);
            await RemoveAsync(CacheKeys.CurrentAcademicYear, cancellationToken);
        }

        public async Task InvalidateClassesCacheAsync(int academicYearId, CancellationToken cancellationToken = default)
        {
            await RemoveAsync(CacheKeys.ClassesByYear(academicYearId), cancellationToken);
        }

        public async Task InvalidateGradeConfigsCacheAsync(int academicYearId, string gradeLevel, int classId, CancellationToken cancellationToken = default)
        {
            await RemoveAsync(CacheKeys.GradeConfigsByClass(academicYearId, gradeLevel, classId), cancellationToken);
        }

        public async Task InvalidateActivePopupCacheAsync(CancellationToken cancellationToken = default)
        {
            await RemoveAsync(CacheKeys.ActivePopupConfig, cancellationToken);
        }
    }
}