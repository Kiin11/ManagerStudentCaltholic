using System.Text.RegularExpressions;
using Hangfire;
using Hangfire.PostgreSql;
using ManagerStudentCaltholic.Extensions;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Middlewares;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Security;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Serilog;
using StackExchange.Redis;

// 1. Init Bootstrap Logger
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);
AppVersionInfo.Initialize(builder.Configuration, builder.Environment.ContentRootPath);

// TASK-706 / FEAT-P5-08: Config limit payload và timeout in Kestrel & Multipart Form layer
builder.Services.Configure<KestrelServerOptions>(options =>
{
    options.Limits.MaxRequestBodySize = 30 * 1024 * 1024; // 30 MB
    options.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(2);
    options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(30);
});

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 30 * 1024 * 1024; // 30 MB
});

// 2. Add Serilog Logging
builder.Host.AddSerilogLogging();

// 3. Registry Database, Reverse Proxy, Security & Rate Limiter
builder.Services
    .AddDatabaseConfiguration(builder.Configuration)
    .AddReverseProxyConfiguration(builder.Configuration)
    .AddApplicationServices(builder.Configuration)
    .AddHybridAuthentication(builder.Configuration, builder.Environment)
    .AddStrictSecurityConfigurations(builder.Configuration, builder.Environment) // task -707: Add Security Headers Middleware
    .AddAppRateLimiter()  // task-705: Add Rate Limiting
    .AddMemoryCache();  // Make sure IMemoryCache active for LookupController

//builder.Services.AddAuthorization(options =>
//{
//    options.AddPolicy("RequireAdminOnly", policy =>
//        policy.RequireRole(UserRole.Admin));

//    options.AddPolicy("RequireSpiritualDirector", policy =>
//        policy.RequireRole(UserRole.SpiritualDirector));

//    options.AddPolicy("RequireExecutiveBoard", policy =>
//        policy.RequireRole(UserRole.ExecutiveBoard, UserRole.Admin));

//    options.AddPolicy("RequireLeadership", policy =>
//        policy.RequireRole(UserRole.Admin, UserRole.SpiritualDirector, UserRole.ExecutiveBoard));

//    options.AddPolicy("RequireStaff", policy =>
//        policy.RequireRole(UserRole.Admin, UserRole.SpiritualDirector, UserRole.ExecutiveBoard, UserRole.BranchHead, UserRole.Teacher));
//});
//builder.Services.AddControllersWithViews();

// 4. FEAT-P3-09: Config Redis Cache Distribution (Auto Fallback )
var redisConnStr = builder.Configuration.GetConnectionString("RedisConnection");
var instancePrefix = builder.Configuration["CacheSettings:InstanceName"] ?? "ParishQLGL:";

if (!string.IsNullOrWhiteSpace(redisConnStr))
{
    builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    {
        var opts = ConfigurationOptions.Parse(redisConnStr);
        opts.AbortOnConnectFail = false;
        opts.ConnectTimeout = 2000;
        opts.SyncTimeout = 2000;
        return ConnectionMultiplexer.Connect(opts);
    });

    builder.Services.AddStackExchangeRedisCache(options =>
    {
        options.InstanceName = instancePrefix;
    });
    builder.Services.AddOptions<RedisCacheOptions>()
        .Configure<IConnectionMultiplexer>((options, mux) =>
        {
            options.ConnectionMultiplexerFactory = () => Task.FromResult(mux);
        });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

// 5. FEAT-P3-10: Config Hangfire using PostgreSQL Storage
var defaultDbConn = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddHangfire(config => config
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(options =>
        options.UseNpgsqlConnection(defaultDbConn),
        new PostgreSqlStorageOptions
        {
            SchemaName = "hangfire",
            PrepareSchemaIfNecessary = true,
            QueuePollInterval = TimeSpan.FromSeconds(5)
        }));

builder.Services.AddHangfireServer(options =>
{
    options.WorkerCount = Math.Max(2, Environment.ProcessorCount);
    options.Queues = new[] { "default", "exports", "maintenance" };
});

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    var allowedHosts = builder.Configuration["AllowedHosts"];
    if (string.IsNullOrWhiteSpace(allowedHosts) || allowedHosts.Trim() == "*")
    {
        app.Logger.LogWarning(
            "SECURITY WARNING: 'AllowedHosts' is set to '*' or empty in non-Development environment. Set explicit domain(s) via AllowedHosts environment variable or appsettings.Production.json.");
    }

    if (!string.IsNullOrWhiteSpace(defaultDbConn))
    {
        if (Regex.IsMatch(defaultDbConn, @"Trust\s*Server\s*Certificate\s*=\s*(true|1|yes)", RegexOptions.IgnoreCase))
        {
            app.Logger.LogWarning(
                "SECURITY WARNING: PostgreSQL connection string enables 'Trust Server Certificate=true'. Use 'SSL Mode=VerifyCA' or 'SSL Mode=VerifyFull' with a trusted CA certificate in non-Development environments.");
        }

        if (!Regex.IsMatch(defaultDbConn, @"SSL\s*Mode\s*=", RegexOptions.IgnoreCase))
        {
            app.Logger.LogWarning(
                "SECURITY WARNING: PostgreSQL connection string lacks explicit 'SSL Mode'. Configure 'SSL Mode=VerifyCA' or 'SSL Mode=VerifyFull' in non-Development environments.");
        }
    }

    if (!string.IsNullOrWhiteSpace(redisConnStr) &&
        !Regex.IsMatch(redisConnStr, @"(^|[,;\s])password\s*=", RegexOptions.IgnoreCase))
    {
        app.Logger.LogWarning(
            "SECURITY WARNING: Redis connection string lacks 'password='. Configure Redis '--requirepass' and include 'password=...' in ConnectionStrings:RedisConnection.");
    }
}

app.ApplyDatabaseMigrations();

// 1. IP & HTTPS from Nginx Reverse Proxy
app.UseForwardedHeaders();

// 2. Logging & Security Headers
app.UseCustomRequestLogging();
app.UseMiddleware<SecurityHeadersMiddleware>();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

/*app.UseStaticFiles()*/;
var contentTypeProvider = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
contentTypeProvider.Mappings[".webmanifest"] = "application/manifest+json";

app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = contentTypeProvider,
    OnPrepareResponse = ctx =>
    {
        var fileName = ctx.File.Name.ToLowerInvariant();
        if (fileName == "sw.js" || fileName == "manifest.json" || fileName.EndsWith(".webmanifest"))
        {
            ctx.Context.Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
        }
    }
});

app.UseRouting();
app.UseCookiePolicy();

// 3. Active Rate Limiter, Authentication & Authorization 
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// 4. FEAT-P3-10: Open Dashboard Hangfire Security Only for Admin at /Admin/Hangfire
app.UseHangfireDashboard("/Admin/Hangfire", new DashboardOptions
{
    Authorization = new[] { new HangfireAdminAuthorizationFilter() },
    DashboardTitle = "Background Task Queue Management - Phu Trung Parish"
});
var vnTimeZone = VietnamTimeHelper.VietnamTimeZone;

// 5. TASK-P3-10.3: Register Recurring Job to automatically clean up Logs > 90 days at 02:00 AM every Sunday
// TASK-P3-12.2 (Job 1): Auto Pre-warm redis Attendence & Task class data every Sunday at 05:30 AM
RecurringJob.AddOrUpdate<IRedisAttendanceService>(
    "prewarm-sunday-attendance-cache",
    service => service.PreWarmDailyAttendanceAndTasksAsync(null),
    "30 5 * * 0", // 05:30 Sunday Morning
    new RecurringJobOptions { TimeZone = vnTimeZone });

// TASK-P3-12.2 (Job 2): Automatically Pre-warm the cache for Thursday Mass at 16:30 every Thursday
RecurringJob.AddOrUpdate<IRedisAttendanceService>(
    "prewarm-thursday-attendance-cache",
    service => service.PreWarmDailyAttendanceAndTasksAsync(null),
    "30 16 * * 4", // 16:30 Thursday Afternoon
    new RecurringJobOptions { TimeZone = vnTimeZone });

// TASK-P3-12.4 / TASK-INF-08 (Job 3): Fallback safety-net job syncing any remaining dirty Redis attendance partitions to PostgreSQL every 2 minutes (primary batched Write-Behind runs every ~5s via AttendanceWriteBehindBackgroundService + immediate single-row DB fallback when Redis is down)
RecurringJob.AddOrUpdate<IRedisAttendanceService>(
    "syncback-redis-attendance-to-db",
    service => service.SyncDirtyAttendancesToDatabaseAsync(null),
    "*/2 * * * *", // Every 2 minutes
    new RecurringJobOptions { TimeZone = vnTimeZone });

// P2-LOG-17 (Job 4): Automatically mark absent students to DB at 20:30 every Thursday (for Thursday Mass)
RecurringJob.AddOrUpdate<IRedisAttendanceService>(
    "auto-mark-absent-thursday",
    service => service.AutoMarkAbsentUncheckedStudentsAsync(null),
    "30 20 * * 4", // 20:30 Thursday
    new RecurringJobOptions { TimeZone = vnTimeZone });

// P2-LOG-17 (Job 5): Automatically mark absent students to DB at 18:30 every Sunday (for Sunday Mass)
RecurringJob.AddOrUpdate<IRedisAttendanceService>(
    "auto-mark-absent-sunday",
    service => service.AutoMarkAbsentUncheckedStudentsAsync(null),
    "30 18 * * 0", // 18:30 Sunday
    new RecurringJobOptions { TimeZone = vnTimeZone });

// FEAT-EVT-POPUP (Job 6): At 00:00 daily (UTC+7), download active popup campaign banners to local disk
// and safely clean up inactive/past/future banners after verifying Google Drive backup.
RecurringJob.AddOrUpdate<IPopupBannerCacheService>(
    "sync-daily-popup-banner-cache",
    service => service.SyncDailyBannerCacheAsync(),
    "0 0 * * *", // 00:00 daily
    new RecurringJobOptions { TimeZone = vnTimeZone });

// FEAT-EVT-POPUP (Job 7): At 02:00 daily (UTC+7), permanently delete soft-deleted banner images from Google Drive.
RecurringJob.AddOrUpdate<IPopupBannerCacheService>(
    "purge-deleted-popup-banners-drive",
    service => service.PurgeDeletedBannersFromDriveAsync(),
    "0 2 * * *", // 02:00 daily
    new RecurringJobOptions { TimeZone = vnTimeZone });

app.MapGet("/health", () => Results.Ok(new { status = "healthy", version = AppVersionInfo.DisplayText, imageTag = AppVersionInfo.ImageTag })).AllowAnonymous();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
