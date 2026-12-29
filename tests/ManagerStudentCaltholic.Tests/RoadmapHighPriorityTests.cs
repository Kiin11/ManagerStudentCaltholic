using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ManagerStudentCaltholic.Controllers;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Extensions;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.ViewModels;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Xunit;

namespace ManagerStudentCaltholic.Tests;

public class RoadmapHighPriorityTests
{
    private static ParishDbContext CreateInMemoryContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<ParishDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ParishDbContext(options);
    }

    private static void ResetRedisCacheCircuit()
    {
        var field = typeof(RedisCacheService).GetField("_circuitOpenUntilTicks", BindingFlags.NonPublic | BindingFlags.Static);
        field?.SetValue(null, 0L);
    }

    private static ClaimsPrincipal BuildPrincipal(long userId, string role, string username = "user", string? managedGrade = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Role, role),
            new(ClaimTypes.Name, username),
            new("FullName", username)
        };
        if (!string.IsNullOrEmpty(managedGrade))
        {
            claims.Add(new("ManagedGradeLevel", managedGrade));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    private sealed class FakeDistributedCache : IDistributedCache
    {
        public Dictionary<string, byte[]> Store { get; } = new(StringComparer.Ordinal);
        public bool ShouldThrow { get; set; }

        public byte[]? Get(string key) => ShouldThrow ? throw new InvalidOperationException("Redis down") : Store.GetValueOrDefault(key);
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) =>
            ShouldThrow ? throw new InvalidOperationException("Redis down") : Task.FromResult(Store.GetValueOrDefault(key));
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
        {
            if (ShouldThrow) throw new InvalidOperationException("Redis down");
            Store[key] = value;
        }
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
        {
            if (ShouldThrow) throw new InvalidOperationException("Redis down");
            Store[key] = value;
            return Task.CompletedTask;
        }
        public void Refresh(string key) { }
        public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;
        public void Remove(string key) => Store.Remove(key);
        public Task RemoveAsync(string key, CancellationToken token = default) { Store.Remove(key); return Task.CompletedTask; }
    }

    private sealed class CountingInMemoryCacheService : ICacheService
    {
        private readonly Dictionary<string, object?> _store = new(StringComparer.Ordinal);
        public int GetCount { get; private set; }
        public int SetCount { get; private set; }
        public bool IsRedisAvailable => true;

        public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
        {
            GetCount++;
            return Task.FromResult(_store.TryGetValue(key, out var val) ? (T?)val : default);
        }

        public Task<Dictionary<string, T?>> GetManyAsync<T>(IEnumerable<string> keys, CancellationToken cancellationToken = default)
        {
            var dict = new Dictionary<string, T?>(StringComparer.Ordinal);
            foreach (var k in keys.Distinct(StringComparer.Ordinal))
            {
                dict[k] = _store.TryGetValue(k, out var val) ? (T?)val : default;
            }
            return Task.FromResult(dict);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
        {
            SetCount++;
            _store[key] = value;
            return Task.CompletedTask;
        }

        public async Task<T> GetOrSetAsync<T>(string key, Func<Task<T>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
        {
            if (_store.TryGetValue(key, out var existing) && existing is T typed)
            {
                GetCount++;
                return typed;
            }
            var fresh = await factory();
            if (fresh != null)
            {
                SetCount++;
                _store[key] = fresh;
            }
            return fresh;
        }

        public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
        {
            _store.Remove(key);
            return Task.CompletedTask;
        }

        public Task InvalidateAcademicYearsCacheAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateClassesCacheAsync(int academicYearId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateGradeConfigsCacheAsync(int academicYearId, string gradeLevel, int classId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateActivePopupCacheAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class DummyClassEvaluationService : IClassEvaluationService
    {
        public ClassEvaluationActionDescriptor ResolveClassEvaluationAction(string? className, string? gradeLevel) => new();
        public Task<bool> CanUserEvaluateClassAsync(ClaimsPrincipal user, int classId) => Task.FromResult(false);
        public Task<ClassEvaluationActionDescriptor> GetClassEvaluationHeaderAsync(int classId) => Task.FromResult(new ClassEvaluationActionDescriptor());
        public Task<ClassEvaluationSheetViewModel> BuildEvaluationSheetAsync(int classId) => Task.FromResult(new ClassEvaluationSheetViewModel());
        public Task<(bool Success, string Message, long? BatchId)> SubmitClassEvaluationAsync(SubmitClassEvaluationRequestDto request, ClaimsPrincipal user, string ipAddress) => Task.FromResult((false, string.Empty, (long?)null));
    }

    public class TrackingMuxProxy : DispatchProxy
    {
        public bool DisposeCalled { get; private set; }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IDisposable.Dispose))
            {
                DisposeCalled = true;
                return null;
            }
            if (targetMethod?.Name == "get_IsConnected")
            {
                return false;
            }
            throw new NotSupportedException($"Unexpected call: {targetMethod?.Name}");
        }
    }

    [Fact]
    public async Task RedisCacheService_SetAsync_SkipsMemoryFallbackWhenRedisHealthy_AndWritesFallbackOnError()
    {
        ResetRedisCacheCircuit();
        try
        {
            var distributed = new FakeDistributedCache();
            var memory = new MemoryCache(new MemoryCacheOptions());
            var config = new ConfigurationBuilder().Build();
            var service = new RedisCacheService(distributed, memory, config, NullLogger<RedisCacheService>.Instance);

            // 1. Khi Redis khỏe -> KHÔNG ghi bản sao vào IMemoryCache
            await service.SetAsync("ATT:HEALTHY", "value-1", TimeSpan.FromMinutes(5));
            Assert.True(distributed.Store.ContainsKey("ATT:HEALTHY"));
            Assert.False(memory.TryGetValue("ATT:HEALTHY", out _));

            // 2. Khi Redis lỗi -> mở circuit breaker và ghi fallback vào IMemoryCache
            distributed.ShouldThrow = true;
            await service.SetAsync("ATT:FALLBACK", "value-2", TimeSpan.FromMinutes(5));
            Assert.True(memory.TryGetValue("ATT:FALLBACK", out string? fallbackVal));
            Assert.Equal("value-2", fallbackVal);
        }
        finally
        {
            ResetRedisCacheCircuit();
        }
    }

    [Fact]
    public async Task RedisCacheService_GetManyAsync_ReturnsExistingAndMissingKeys()
    {
        ResetRedisCacheCircuit();
        var distributed = new FakeDistributedCache();
        var memory = new MemoryCache(new MemoryCacheOptions());
        var config = new ConfigurationBuilder().Build();
        var service = new RedisCacheService(distributed, memory, config, NullLogger<RedisCacheService>.Instance);

        await service.SetAsync("idemp:1", "1", TimeSpan.FromMinutes(5));
        await service.SetAsync("idemp:2", "ok", TimeSpan.FromMinutes(5));

        var map = await service.GetManyAsync<string>(new[] { "idemp:1", "idemp:2", "idemp:missing", "idemp:1", "" });

        Assert.Equal(3, map.Count);
        Assert.Equal("1", map["idemp:1"]);
        Assert.Equal("ok", map["idemp:2"]);
        Assert.Null(map["idemp:missing"]);
    }

    [Fact]
    public async Task StaffSelfActionGuard_GetLinkedStudentIdAsync_CachesNullAndNonNullValues()
    {
        await using var db = CreateInMemoryContext(nameof(StaffSelfActionGuard_GetLinkedStudentIdAsync_CachesNullAndNonNullValues));
        var student = new Student { Id = 77, StudentCode = "DB001", FirstName = "A", LastName = "B", DateOfBirth = new DateTime(2012, 1, 1), IsActive = true };
        var linkedUser = new User { Id = 1, Username = "prob", PasswordHash = "x", FirstName = "P", Role = UserRole.ProbationaryTeacher, LinkedStudentId = 77, IsActive = true };
        var regularUser = new User { Id = 2, Username = "teacher", PasswordHash = "x", FirstName = "T", Role = UserRole.Teacher, LinkedStudentId = null, IsActive = true };
        db.Students.Add(student);
        db.Users.AddRange(linkedUser, regularUser);
        await db.SaveChangesAsync();

        var cache = new CountingInMemoryCacheService();

        // Lần 1: DB miss -> cache set
        Assert.Equal(77L, await StaffSelfActionGuard.GetLinkedStudentIdAsync(db, cache, 1));
        Assert.Null(await StaffSelfActionGuard.GetLinkedStudentIdAsync(db, cache, 2));
        Assert.Equal(2, cache.SetCount);

        // Xóa dữ liệu khỏi DB để xác minh lần 2 đọc 100% từ cache (kể cả null)
        db.Users.RemoveRange(linkedUser, regularUser);
        await db.SaveChangesAsync();

        Assert.Equal(77L, await StaffSelfActionGuard.GetLinkedStudentIdAsync(db, cache, 1));
        Assert.Null(await StaffSelfActionGuard.GetLinkedStudentIdAsync(db, cache, 2));
        Assert.Equal(2, cache.SetCount);
    }

    [Fact]
    public async Task GradesController_SaveSingleCell_UsesCachedConfigsAndReturnsUpdatedAverage()
    {
        await using var db = CreateInMemoryContext(nameof(GradesController_SaveSingleCell_UsesCachedConfigsAndReturnsUpdatedAverage));
        using var redis = new RedisAttendanceReviewService(new ConfigurationBuilder().Build(), NullLogger<RedisAttendanceReviewService>.Instance);

        var year = new AcademicYear { Id = 1, Name = "2026-2027", StartDate = new DateTime(2026, 9, 1), EndDate = new DateTime(2027, 5, 31), IsCurrent = true };
        var cls = new ClassRoom { Id = 10, Name = "Bao Đồng 1", GradeLevel = GradeLevel.BaoDong, AcademicYearId = 1, IsGradeLocked = false };
        var teacher = new User { Id = 50, Username = "head1", PasswordHash = "x", FirstName = "Head", Role = UserRole.Teacher, IsActive = true };
        var student = new Student { Id = 500, StudentCode = "BD1001", ChristianName = "Giuse", FirstName = "Nguyễn Văn", LastName = "An", DateOfBirth = new DateTime(2012, 1, 1), IsActive = true };
        var enr = new Enrollment { Id = 9001, StudentId = 500, ClassRoomId = 10, AcademicYearId = 1 };

        var col15 = new GradeConfiguration { Id = 1, AcademicYearId = 1, GradeLevel = GradeLevel.BaoDong, ClassRoomId = 10, Semester = 1, ColumnIndex = 1, ScoreType = "15_MIN", DisplayName = "15p", WeightFactor = 1 };
        var colAtt = new GradeConfiguration { Id = 2, AcademicYearId = 1, GradeLevel = GradeLevel.BaoDong, ClassRoomId = 10, Semester = 1, ColumnIndex = 2, ScoreType = GradeConfiguration.ScoreTypeAttendance, DisplayName = "Chuyên cần", WeightFactor = 1 };

        db.AcademicYears.Add(year);
        db.Classes.Add(cls);
        db.Users.Add(teacher);
        db.ClassTeachers.Add(new ClassTeacher { Id = 1, ClassRoomId = 10, AcademicYearId = 1, UserId = 50, TeacherName = "Head", RoleInClass = "HEAD" });
        db.Students.Add(student);
        db.Enrollments.Add(enr);
        db.GradeConfigurations.AddRange(col15, colAtt);
        db.GradeRecords.Add(new GradeRecord { Id = 1, EnrollmentId = 9001, GradeConfigurationId = 2, Score = 10.0m });
        await db.SaveChangesAsync();

        var cache = new CountingInMemoryCacheService();
        // Nạp sẵn cache cấu hình điểm trước khi gọi SaveSingleCell
        await cache.SetAsync(CacheKeys.GradeConfigsByClass(1, GradeLevel.BaoDong, 10), new List<GradeConfiguration> { col15, colAtt });

        var reviewSvc = new AttendanceScoreReviewService(db, redis, new GradeCalculationService(), cache, NullLogger<AttendanceScoreReviewService>.Instance);
        var controller = new GradesController(db, new GradeCalculationService(), NullLogger<GradesController>.Instance, cache, new DummyClassEvaluationService(), reviewSvc)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = BuildPrincipal(50, UserRole.Teacher, "head1") }
            }
        };

        var result = await controller.SaveSingleCell(new SaveGradeItemDto { EnrollmentId = 9001, GradeConfigurationId = 1, Score = 8.0m });
        var json = Assert.IsType<JsonResult>(result);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(json.Value));
        Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("9.00", doc.RootElement.GetProperty("semesterAverage").GetString());
        Assert.False(doc.RootElement.GetProperty("missingAttendance").GetBoolean());
        Assert.True(cache.GetCount >= 1);
    }

    [Fact]
    public void RedisAttendanceReviewService_UsesSharedMultiplexerWithoutDisposingIt()
    {
        var proxy = DispatchProxy.Create<IConnectionMultiplexer, TrackingMuxProxy>();
        var tracker = (TrackingMuxProxy)(object)proxy;

        var config = new ConfigurationBuilder().Build();
        var service = new RedisAttendanceReviewService(config, NullLogger<RedisAttendanceReviewService>.Instance, proxy);
        service.Dispose();

        Assert.False(tracker.DisposeCalled);
        Assert.Equal("dryrun:score_hash:2026:HK1:10:50", RedisAttendanceReviewService.BuildDryRunHashKey(2026, 1, 10, 50));
        Assert.Equal("draft:attendance_score_hash:2026:HK2:10:50", RedisAttendanceReviewService.BuildDraftHashKey(2026, 2, 10, 50));
    }

    [Fact]
    public async Task StudentPlacementController_IsRemoved_AndFallbackPolicyRequiresAuthenticatedUser()
    {
        var legacyType = Type.GetType("ManagerStudentCaltholic.Controllers.StudentPlacementController, ManagerStudentCaltholic");
        Assert.Null(legacyType);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:SecretKey"] = "SuperSecretUnitTestKey_AtLeast_32_Bytes_Long!",
                ["JwtSettings:Issuer"] = "TestIssuer",
                ["JwtSettings:Audience"] = "TestAudience"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHybridAuthentication(config);

        await using var sp = services.BuildServiceProvider();
        var policyProvider = sp.GetRequiredService<IAuthorizationPolicyProvider>();
        var fallbackPolicy = await policyProvider.GetFallbackPolicyAsync();

        Assert.NotNull(fallbackPolicy);
        Assert.Contains(fallbackPolicy!.Requirements, r => r is Microsoft.AspNetCore.Authorization.Infrastructure.DenyAnonymousAuthorizationRequirement);
    }

    [Fact]
    public async Task TokenService_AccessTokenTtlDefaultsTo30Minutes_AndJwtOnTokenValidatedRejectsLockedUser()
    {
        var dbName = nameof(TokenService_AccessTokenTtlDefaultsTo30Minutes_AndJwtOnTokenValidatedRejectsLockedUser);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:SecretKey"] = "SuperSecretUnitTestKey_AtLeast_32_Bytes_Long!",
                ["JwtSettings:Issuer"] = "TestIssuer",
                ["JwtSettings:Audience"] = "TestAudience"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ICacheService, CountingInMemoryCacheService>();
        services.AddDbContext<ParishDbContext>(opts => opts.UseInMemoryDatabase(dbName));
        services.AddHybridAuthentication(config);

        await using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParishDbContext>();

        var lockedUser = new User { Id = 99, Username = "locked", PasswordHash = "x", FirstName = "Locked", Role = UserRole.Teacher, IsActive = false };
        var activeUser = new User { Id = 100, Username = "active", PasswordHash = "x", FirstName = "Active", Role = UserRole.Teacher, IsActive = true };
        db.Users.AddRange(lockedUser, activeUser);
        await db.SaveChangesAsync();

        // 1. TTL mặc định khi thiếu cấu hình AccessTokenExpirationMinutes = 30 phút
        var tokenService = new TokenService(config, db, NullLogger<TokenService>.Instance);
        var jwt = tokenService.GenerateAccessToken(activeUser);
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(jwt);
        var lifetime = parsed.ValidTo - parsed.ValidFrom;
        Assert.InRange(lifetime.TotalMinutes, 29.5, 30.5);

        var refreshToken = tokenService.GenerateRefreshToken(activeUser.Id, "127.0.0.1");
        var refreshLifetimeDays = (refreshToken.ExpiresAt - DateTime.UtcNow).TotalDays;
        Assert.InRange(refreshLifetimeDays, 29.9, 30.1);

        // 2. Kiểm tra JwtBearerEvents.OnTokenValidated từ chối tài khoản bị khóa, đổi role và chấp nhận tài khoản hợp lệ
        var jwtOptions = sp.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        Assert.NotNull(jwtOptions.Events?.OnTokenValidated);

        var scheme = new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));

        var lockedHttp = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var lockedCtx = new TokenValidatedContext(lockedHttp, scheme, jwtOptions)
        {
            Principal = BuildPrincipal(99, UserRole.Teacher, "locked")
        };
        await jwtOptions.Events!.OnTokenValidated!(lockedCtx);
        Assert.NotNull(lockedCtx.Result?.Failure);

        var activeHttp = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var activeCtx = new TokenValidatedContext(activeHttp, scheme, jwtOptions)
        {
            Principal = BuildPrincipal(100, UserRole.Teacher, "active")
        };
        await jwtOptions.Events!.OnTokenValidated!(activeCtx);
        Assert.Null(activeCtx.Result?.Failure);

        var staleRoleHttp = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var staleRoleCtx = new TokenValidatedContext(staleRoleHttp, scheme, jwtOptions)
        {
            Principal = BuildPrincipal(100, UserRole.Admin, "active")
        };
        await jwtOptions.Events!.OnTokenValidated!(staleRoleCtx);
        Assert.NotNull(staleRoleCtx.Result?.Failure);
    }
}
