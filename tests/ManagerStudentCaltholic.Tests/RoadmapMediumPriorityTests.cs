using System.Security.Claims;
using ManagerStudentCaltholic.Controllers;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Extensions;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Middlewares;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.Options;
using ManagerStudentCaltholic.Models.ViewModels;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ManagerStudentCaltholic.Tests;

public class RoadmapMediumPriorityTests
{
    private static ParishDbContext CreateInMemoryContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<ParishDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ParishDbContext(options);
    }

    private static ClaimsPrincipal BuildPrincipal(long userId, string role, string username = "user")
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Role, role),
            new(ClaimTypes.Name, username),
            new("FullName", username)
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    private sealed class FakePasswordHasher : IPasswordHasherService
    {
        public string HashPassword(string password) => $"HASH:{password}";
        public bool VerifyPassword(string password, string passwordHash) => passwordHash == $"HASH:{password}";
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public FakeHostEnvironment(string environmentName) => EnvironmentName = environmentName;
        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "ManagerStudentCaltholic";
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class NoOpCacheService : ICacheService
    {
        public bool IsRedisAvailable => false;
        public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) => Task.FromResult(default(T));
        public Task<Dictionary<string, T?>> GetManyAsync<T>(IEnumerable<string> keys, CancellationToken cancellationToken = default) => Task.FromResult(new Dictionary<string, T?>(StringComparer.Ordinal));
        public Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<T> GetOrSetAsync<T>(string key, Func<Task<T>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default) => factory();
        public Task RemoveAsync(string key, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateAcademicYearsCacheAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateClassesCacheAsync(int academicYearId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateGradeConfigsCacheAsync(int academicYearId, string gradeLevel, int classId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateActivePopupCacheAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task AttendanceController_Statistics_ComputesAllCountersViaSqlGroupByAccurately()
    {
        await using var db = CreateInMemoryContext(nameof(AttendanceController_Statistics_ComputesAllCountersViaSqlGroupByAccurately));

        var year = new AcademicYear { Id = 1, Name = "2026-2027", StartDate = new DateTime(2026, 9, 1), EndDate = new DateTime(2027, 5, 31), IsCurrent = true };
        var cls = new ClassRoom { Id = 10, Name = "Bao Đồng 1", GradeLevel = GradeLevel.BaoDong, AcademicYearId = 1 };
        var student1 = new Student { Id = 1, StudentCode = "BD1001", ChristianName = "Giuse", FirstName = "Nguyễn Văn", LastName = "An", DateOfBirth = new DateTime(2012, 1, 1), IsActive = true };
        var enr1 = new Enrollment { Id = 101, StudentId = 1, ClassRoomId = 10, AcademicYearId = 1 };

        db.AcademicYears.Add(year);
        db.Classes.Add(cls);
        db.Students.Add(student1);
        db.Enrollments.Add(enr1);
        db.Attendances.AddRange(
            // CN 1: Lễ Xếp hàng, Học Có mặt
            new Attendance { Id = 1, EnrollmentId = 101, AttendanceDate = new DateTime(2026, 9, 13, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Sunday, AttendedMass = true, MassStatus = AttendanceStatus.LinedUp, ClassAttended = true, ClassStatus = AttendanceStatus.Present },
            // CN 2: Lễ Đi trễ, Học Đi trễ
            new Attendance { Id = 2, EnrollmentId = 101, AttendanceDate = new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Sunday, AttendedMass = true, MassStatus = AttendanceStatus.Late, ClassAttended = true, ClassStatus = AttendanceStatus.Late },
            // CN 3: Lễ Có phép, Học Không phép
            new Attendance { Id = 3, EnrollmentId = 101, AttendanceDate = new DateTime(2026, 9, 27, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Sunday, AttendedMass = false, MassStatus = AttendanceStatus.AbsentPermitted, ClassAttended = false, ClassStatus = AttendanceStatus.AbsentUnpermitted },
            // Thứ 5: 1 Có mặt, 1 Có phép
            new Attendance { Id = 4, EnrollmentId = 101, AttendanceDate = new DateTime(2026, 9, 10, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Thursday, AttendedMass = true, MassStatus = AttendanceStatus.Present, ClassAttended = false, ClassStatus = AttendanceStatus.AbsentUnpermitted },
            new Attendance { Id = 5, EnrollmentId = 101, AttendanceDate = new DateTime(2026, 9, 17, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Thursday, AttendedMass = false, MassStatus = AttendanceStatus.AbsentPermitted, ClassAttended = false, ClassStatus = AttendanceStatus.AbsentUnpermitted }
        );
        await db.SaveChangesAsync();

        var controller = new AttendanceController(db, NullLogger<AttendanceController>.Instance, null!, null!, new NoOpCacheService())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = BuildPrincipal(1, UserRole.Admin, "admin") }
            }
        };

        var result = await controller.Statistics(classId: 10);
        var view = Assert.IsType<ViewResult>(result);
        var vm = Assert.IsType<AttendanceStatisticsViewModel>(view.Model);

        Assert.Equal(3, vm.TotalMassSessions);
        var row = Assert.Single(vm.StudentStats);
        Assert.Equal(1, row.MassLinedUpCount);
        Assert.Equal(0, row.MassPresentCount);
        Assert.Equal(1, row.MassLateCount);
        Assert.Equal(1, row.MassAbsentPermitted);
        Assert.Equal(0, row.MassAbsentUnpermitted);

        Assert.Equal(1, row.MassThuPresentCount);
        Assert.Equal(1, row.MassThuAbsentPermitted);
        Assert.Equal(0, row.MassThuAbsentUnpermitted);

        Assert.Equal(1, row.ClassPresentCount);
        Assert.Equal(1, row.ClassLateCount);
        Assert.Equal(0, row.ClassAbsentPermitted);
        Assert.Equal(1, row.ClassAbsentUnpermitted);
    }

    [Fact]
    public async Task SecurityHeadersMiddleware_GeneratesPerRequestNonce_AndSupportsStrictCspToggle()
    {
        // 1. Mặc định (EnforceStrictCsp = false): giữ tương thích + phát kèm CSP-Report-Only dùng nonce (không có unsafe-inline)
        var compatMiddleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask, new ConfigurationBuilder().Build());
        var ctx1 = new DefaultHttpContext();
        var ctx2 = new DefaultHttpContext();
        await compatMiddleware.InvokeAsync(ctx1);
        await compatMiddleware.InvokeAsync(ctx2);

        var nonce1 = SecurityHeadersMiddleware.GetCspNonce(ctx1);
        var nonce2 = SecurityHeadersMiddleware.GetCspNonce(ctx2);
        Assert.False(string.IsNullOrWhiteSpace(nonce1));
        Assert.NotEqual(nonce1, nonce2);

        var reportOnly = ctx1.Response.Headers["Content-Security-Policy-Report-Only"].ToString();
        Assert.Contains($"'nonce-{nonce1}'", reportOnly);
        Assert.DoesNotContain("'unsafe-inline'", reportOnly);

        // 2. Strict mode (EnforceStrictCsp = true): CSP chính dùng nonce và loại bỏ hoàn toàn unsafe-inline
        var strictConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SecurityHeaders:EnforceStrictCsp"] = "true" })
            .Build();
        var strictMiddleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask, strictConfig);
        var strictCtx = new DefaultHttpContext();
        await strictMiddleware.InvokeAsync(strictCtx);

        var strictNonce = SecurityHeadersMiddleware.GetCspNonce(strictCtx);
        var strictCsp = strictCtx.Response.Headers["Content-Security-Policy"].ToString();
        Assert.Contains($"'nonce-{strictNonce}'", strictCsp);
        Assert.DoesNotContain("'unsafe-inline'", strictCsp);
        Assert.False(strictCtx.Response.Headers.ContainsKey("Content-Security-Policy-Report-Only"));
    }

    [Fact]
    public async Task AccountController_Login_ReturnsUniformErrorMessageAcrossAllFailureReasons()
    {
        await using var db = CreateInMemoryContext(nameof(AccountController_Login_ReturnsUniformErrorMessageAcrossAllFailureReasons));
        var hasher = new FakePasswordHasher();
        db.Users.AddRange(
            new User { Id = 1, Username = "inactive_user", PasswordHash = hasher.HashPassword("pass"), FirstName = "A", Role = UserRole.Teacher, IsActive = false },
            new User { Id = 2, Username = "locked_user", PasswordHash = hasher.HashPassword("pass"), FirstName = "B", Role = UserRole.Teacher, IsActive = true, LockoutEnd = DateTime.UtcNow.AddMinutes(15) },
            new User { Id = 3, Username = "valid_user", PasswordHash = hasher.HashPassword("right"), FirstName = "C", Role = UserRole.Teacher, IsActive = true, AccessFailedCount = 0 }
        );
        await db.SaveChangesAsync();

        var controller = new AccountController(
            db,
            hasher,
            tokenService: null!,
            NullLogger<AccountController>.Instance,
            profileHistoryService: null!,
            storageService: null!,
            imageOptimizationService: null!,
            Options.Create(new GoogleDriveOptions()))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        async Task<string> GetFailureMessageAsync(string username, string password)
        {
            controller.ModelState.Clear();
            var res = await controller.Login(new LoginRequestDto { Username = username, Password = password });
            Assert.IsType<ViewResult>(res);
            return controller.ModelState[string.Empty]!.Errors.Single().ErrorMessage;
        }

        var msgNotFound = await GetFailureMessageAsync("nonexistent_user", "whatever");
        var msgInactive = await GetFailureMessageAsync("inactive_user", "pass");
        var msgLocked = await GetFailureMessageAsync("locked_user", "pass");
        var msgWrongPwd = await GetFailureMessageAsync("valid_user", "wrong");

        // Sai đủ 5 lần để kích hoạt lockout
        string msgLockoutTrigger = string.Empty;
        for (int i = 0; i < 4; i++)
        {
            msgLockoutTrigger = await GetFailureMessageAsync("valid_user", "wrong");
        }

        Assert.Equal(msgNotFound, msgInactive);
        Assert.Equal(msgNotFound, msgLocked);
        Assert.Equal(msgNotFound, msgWrongPwd);
        Assert.Equal(msgNotFound, msgLockoutTrigger);
        Assert.DoesNotContain("valid_user", msgLockoutTrigger);
        Assert.DoesNotContain("lần thử", msgWrongPwd);
    }

    [Fact]
    public async Task SecurityConfig_UsesCookieSecurePolicyAlwaysInProduction_AndSameAsRequestInDevelopment()
    {
        var baseConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:SecretKey"] = "SuperSecretUnitTestKey_AtLeast_32_Bytes_Long!",
                ["JwtSettings:Issuer"] = "TestIssuer",
                ["JwtSettings:Audience"] = "TestAudience"
            })
            .Build();

        // Development
        var devServices = new ServiceCollection();
        devServices.AddLogging();
        var devEnv = new FakeHostEnvironment(Environments.Development);
        devServices.AddHybridAuthentication(baseConfig, devEnv);
        devServices.AddStrictSecurityConfigurations(baseConfig, devEnv);
        await using var devSp = devServices.BuildServiceProvider();

        var devCookie = devSp.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        Assert.Equal(CookieSecurePolicy.SameAsRequest, devCookie.Cookie.SecurePolicy);
        var devCookiePolicy = devSp.GetRequiredService<IOptions<CookiePolicyOptions>>().Value;
        Assert.Equal(CookieSecurePolicy.SameAsRequest, devCookiePolicy.Secure);
        var devAntiforgery = devSp.GetRequiredService<IOptions<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions>>().Value;
        Assert.Equal(CookieSecurePolicy.SameAsRequest, devAntiforgery.Cookie.SecurePolicy);

        // Production
        var tempKeysDir = Path.Combine(Path.GetTempPath(), $"parish-dp-test-{Guid.NewGuid():N}");
        try
        {
            var prodConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["JwtSettings:SecretKey"] = "SuperSecretUnitTestKey_AtLeast_32_Bytes_Long!",
                    ["JwtSettings:Issuer"] = "TestIssuer",
                    ["JwtSettings:Audience"] = "TestAudience",
                    ["Security:DataProtectionKeysPath"] = tempKeysDir
                })
                .Build();

            var prodServices = new ServiceCollection();
            prodServices.AddLogging();
            var prodEnv = new FakeHostEnvironment(Environments.Production);
            prodServices.AddHybridAuthentication(prodConfig, prodEnv);
            prodServices.AddStrictSecurityConfigurations(prodConfig, prodEnv);
            await using var prodSp = prodServices.BuildServiceProvider();

            var prodCookie = prodSp.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(CookieAuthenticationDefaults.AuthenticationScheme);
            Assert.Equal(CookieSecurePolicy.Always, prodCookie.Cookie.SecurePolicy);
            var prodCookiePolicy = prodSp.GetRequiredService<IOptions<CookiePolicyOptions>>().Value;
            Assert.Equal(CookieSecurePolicy.Always, prodCookiePolicy.Secure);
            var prodAntiforgery = prodSp.GetRequiredService<IOptions<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions>>().Value;
            Assert.Equal(CookieSecurePolicy.SameAsRequest, prodAntiforgery.Cookie.SecurePolicy);

            // Đảm bảo internal HTTP health probe (/Account/Login qua cổng 8080) không bị Antiforgery ném InvalidOperationException
            var antiforgeryService = prodSp.GetRequiredService<Microsoft.AspNetCore.Antiforgery.IAntiforgery>();
            var plainHttpContext = new DefaultHttpContext { RequestServices = prodSp };
            plainHttpContext.Request.Scheme = "http";
            var tokens = antiforgeryService.GetAndStoreTokens(plainHttpContext);
            Assert.False(string.IsNullOrEmpty(tokens.RequestToken));
        }
        finally
        {
            if (Directory.Exists(tempKeysDir))
            {
                Directory.Delete(tempKeysDir, recursive: true);
            }
        }
    }
}
