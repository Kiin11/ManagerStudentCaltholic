using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.Options;
using ManagerStudentCaltholic.Security;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using IPNetwork = Microsoft.AspNetCore.HttpOverrides.IPNetwork;

namespace ManagerStudentCaltholic.Extensions
{
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Registers the ParishDbContext with the specified connection string from the configuration.
        /// PostGreSQL 
        /// </summary>
        /// <param name="services"></param>
        /// <param name="configuration"></param>
        /// <returns></returns>
        public static IServiceCollection AddDatabaseConfiguration(this IServiceCollection services, IConfiguration configuration)
        {
            var connectionString = configuration.GetConnectionString("DefaultConnection");

            // Performance Optimization: DbContext pooling (reuses context instances + reduces per-request EF allocations)
            // Keep SingleQuery default (explicit .AsSplitQuery() is already applied on multi-collection Include queries)
            services.AddDbContextPool<ParishDbContext>(options =>
                options.UseNpgsql(connectionString, npgsqlOptions =>
                {
                    // Tự động retry khi kết nối DB bị gián đoạn tạm thời (fail-fast hơn để không nghẽn Kestrel thread pool)
                    npgsqlOptions.EnableRetryOnFailure(
                        maxRetryCount: 3,
                        maxRetryDelay: TimeSpan.FromSeconds(3),
                        errorCodesToAdd: null);
                }),
                poolSize: 64);

            return services;
        }

        /// <summary>
        /// SEC-APP-05 / SEC-NEW-07 FIX: Chống giả mạo X-Forwarded-For bằng cách đọc cấu hình ReverseProxy
        /// (mặc định ForwardLimit = 1, chỉ tin cậy Loopback và dải Docker bridge hẹp 172.16.0.0/12).
        /// </summary>
        public static IServiceCollection AddReverseProxyConfiguration(this IServiceCollection services)
            => services.AddReverseProxyConfiguration(configuration: null);

        /// <summary>
        /// Cấu hình Reverse Proxy đọc từ IConfiguration (ReverseProxy:ForwardLimit, KnownProxies, KnownNetworks).
        /// </summary>
        public static IServiceCollection AddReverseProxyConfiguration(this IServiceCollection services, IConfiguration? configuration)
        {
            var configuredLimit = configuration?.GetValue<int?>("ReverseProxy:ForwardLimit");
            int forwardLimit = configuredLimit is > 0 ? configuredLimit.Value : 1;

            var configuredProxies = configuration?.GetSection("ReverseProxy:KnownProxies").Get<string[]>();
            var configuredNetworks = configuration?.GetSection("ReverseProxy:KnownNetworks").Get<string[]>();

            services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = forwardLimit;
                options.RequireHeaderSymmetry = false;

                options.KnownProxies.Clear();
                options.KnownNetworks.Clear();

                bool addedProxy = false;
                if (configuredProxies is { Length: > 0 })
                {
                    foreach (var rawProxy in configuredProxies)
                    {
                        if (!string.IsNullOrWhiteSpace(rawProxy) && IPAddress.TryParse(rawProxy.Trim(), out var proxyIp))
                        {
                            options.KnownProxies.Add(proxyIp);
                            addedProxy = true;
                        }
                    }
                }

                if (!addedProxy)
                {
                    options.KnownProxies.Add(IPAddress.Loopback);
                    options.KnownProxies.Add(IPAddress.IPv6Loopback);
                }

                bool addedNetwork = false;
                if (configuredNetworks is { Length: > 0 })
                {
                    foreach (var rawNetwork in configuredNetworks)
                    {
                        if (TryParseIpNetwork(rawNetwork, out var network) && network != null)
                        {
                            options.KnownNetworks.Add(network);
                            addedNetwork = true;
                        }
                    }
                }

                if (!addedNetwork)
                {
                    options.KnownNetworks.Add(new IPNetwork(IPAddress.Parse("172.16.0.0"), 12));
                }
            });

            return services;
        }

        private static bool TryParseIpNetwork(string? cidr, out IPNetwork? network)
        {
            network = null;
            if (string.IsNullOrWhiteSpace(cidr))
            {
                return false;
            }

            var parts = cidr.Trim().Split('/');
            if (parts.Length != 2)
            {
                return false;
            }

            if (!IPAddress.TryParse(parts[0].Trim(), out var prefix))
            {
                return false;
            }

            if (!int.TryParse(parts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int prefixLength))
            {
                return false;
            }

            int maxPrefixLength = prefix.AddressFamily == AddressFamily.InterNetworkV6 ? 128 : 32;
            if (prefixLength < 0 || prefixLength > maxPrefixLength)
            {
                return false;
            }

            network = new IPNetwork(prefix, prefixLength);
            return true;
        }

        /// <summary>
        /// Registry Business Services and bind application configuration options.
        /// </summary>
        public static IServiceCollection AddApplicationServices(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<GoogleDriveOptions>(configuration.GetSection(GoogleDriveOptions.SectionName));
            services.Configure<DriveLogUploadOptions>(configuration.GetSection(DriveLogUploadOptions.SectionName));

            services.AddScoped<IDriveLogUploadService, DriveLogUploadService>();
            services.AddHostedService<DriveLogUploadBackgroundService>();
            services.AddSingleton<IRestoredDriveLogService, RestoredDriveLogService>();
            services.AddHostedService<RestoredLogCleanupBackgroundService>();
            services.AddScoped<ILocalMediaMigrationService, LocalMediaMigrationService>();

            return services.AddApplicationServices();
        }

        /// <summary>
        /// Registry Bussiness Services for the application, such as IAttendanceService, IStudentService, etc.
        /// </summary>
        /// <param name="services"></param>
        /// <returns></returns>
        public static IServiceCollection AddApplicationServices(this IServiceCollection services)
        {
            // Sẽ đăng ký các Service như IAttendanceService, IStudentService ở đây
            services.AddScoped<IStudentCodeGenerator, StudentCodeGenerator>();
            services.AddScoped<IStudentExcelService, StudentExcelService>();
            services.AddScoped<IQrCodeService, QrCodeService>();
            services.AddScoped<IPasswordHasherService, PasswordHasherService>();
            services.AddScoped<ITokenService, TokenService>();
            services.AddSingleton<LogRetentionBackgroundService>();
            services.AddSingleton<IAuthorizationHandler, GradeScopeHandler>();
            services.AddScoped<ILessonPlanImportService, LessonPlanImportService>();
            services.AddScoped<IClassCurriculumService, ClassCurriculumService>();
            services.AddScoped<IGradeCalculationService, GradeCalculationService>();
            services.AddScoped<IGradePermissionService, GradePermissionService>();
            services.AddScoped<IStudentPlacementService, StudentPlacementService>();
            services.AddScoped<IPromotionEvaluationService, PromotionEvaluationService>();
            // FEAT-P3-03 (TASK-P3-03.2): Đăng ký Service quản lý Sổ bộ Bí tích điện tử
            services.AddScoped<ISacramentRegistryService, SacramentRegistryService>();
            services.AddScoped<ISacramentEvaluationService, SacramentEvaluationService>();

            // FEAT-P3-09:RedisCache 
            services.AddScoped<ICacheService, RedisCacheService>();

            // FEAT-P3-10: Hangfire Background Job Service
            services.AddScoped<IBackgroundExportJobService, BackgroundExportJobService>();
            services.AddSingleton<ILogMaintenanceJobService>(sp => sp.GetRequiredService<LogRetentionBackgroundService>());
            services.AddHostedService(sp => sp.GetRequiredService<LogRetentionBackgroundService>());

            // Bổ sung vào Program.cs (cùng cụm đăng ký dịch vụ trước dòng var app = builder.Build();):
            services.AddSingleton<SystemMetricsCollector>();
            services.AddOptions<ContainerMonitoringOptions>()
                    .BindConfiguration(ContainerMonitoringOptions.SectionName);
            services.AddHttpClient("ContainerMonitoring", client =>
            {
                client.Timeout = TimeSpan.FromSeconds(2);
            });
            services.AddSingleton<IContainerRamMonitoringService, ContainerRamMonitoringService>();
            // TASK-INF-08: Tín hiệu gom nhóm & BackgroundService đồng bộ Write-Behind điểm danh QR từ Redis xuống PostgreSQL
            services.AddSingleton<IAttendanceFlushSignal, AttendanceWriteBehindSignal>();
            services.AddHostedService<AttendanceWriteBehindBackgroundService>();
            services.AddScoped<IRedisAttendanceService, RedisAttendanceService>();
            services.AddScoped<IMassCampaignService, MassCampaignService>();
            services.AddScoped<IClassEvaluationService, ClassEvaluationService>();
            services.AddScoped<IStudentCodeRolloverService, StudentCodeRolloverService>();
            services.AddScoped<IAttendanceDisputeService, AttendanceDisputeService>();
            services.AddScoped<IFeatureNavigationService, FeatureNavigationService>();
            services.AddScoped<IDeviceStudentRecognitionService, DeviceStudentRecognitionService>();
            // FEAT-P5-01: Service Truy vấn 360 độ Thiếu nhi Nội bộ
            services.AddScoped<IStaffStudentLookupService, StaffStudentLookupService>();
            // TASK-04.1 (Phase 6): Service tổng hợp Profile Lịch sử Kép & 5 Cột mốc Đức tin
            services.AddScoped<IProfileHistoryService, ProfileHistoryService>();
            // FEAT-P5-08: Dịch vụ lưu trữ Google Drive & Tối ưu hình ảnh WebP
            services.AddScoped<IGoogleDriveStorageService, GoogleDriveStorageService>();
            services.AddSingleton<IImageOptimizationService, ImageOptimizationService>();

            // FEAT-P6-02: Xem xét, Gợi ý & Chốt Điểm Chuyên Cần (Redis Dry-run/Draft TTL 12h + Nghiệp vụ 5 bước)
            services.AddSingleton<IRedisAttendanceReviewService, RedisAttendanceReviewService>();
            services.AddScoped<IAttendanceFormulaConfigService, AttendanceFormulaConfigService>();
            services.AddScoped<IAttendanceScoreReviewService, AttendanceScoreReviewService>();

            // FEAT-EVT-POPUP: Dịch vụ In-App Popup Banner & Đổi Ảnh Nền theo Tuần/Mùa (UTC+7 + Redis Cache metadata)
            // và bộ đệm file ảnh local (Local-first, không lưu ảnh trên Redis) + Job 00:00 đồng bộ/dọn dẹp
            services.AddScoped<IInAppPopupService, InAppPopupService>();
            services.AddScoped<IPopupBannerCacheService, PopupBannerCacheService>();

            return services;
        }


        /// <summary>
        /// CẤU HÌNH HYBRID AUTHENTICATION
        /// </summary>
        /// <param name="services"></param>
        /// <param name="configuration"></param>
        /// <returns></returns>
        internal static CookieSecurePolicy ResolveCookieSecurePolicy(IConfiguration? configuration, IHostEnvironment? environment)
        {
            var configured = configuration?.GetValue<bool?>("Security:RequireSecureCookies");
            if (configured.HasValue)
            {
                return configured.Value ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
            }

            return environment != null && !environment.IsDevelopment()
                ? CookieSecurePolicy.Always
                : CookieSecurePolicy.SameAsRequest;
        }

        public static IServiceCollection AddHybridAuthentication(
            this IServiceCollection services,
            IConfiguration configuration,
            IHostEnvironment? environment = null)
        {
            var jwtSettings = configuration.GetSection("JwtSettings");
            var secretKey = jwtSettings["SecretKey"];

            // SEC-01 FIX: Không dùng khóa fallback cứng, kiểm tra độ dài tối thiểu 32 ký tự (256-bit)
            if (string.IsNullOrWhiteSpace(secretKey) || secretKey.Length < 32)
            {
                throw new InvalidOperationException(
                    "Lỗi cấu hình bảo mật: 'JwtSettings:SecretKey' chưa được thiết lập trong biến môi trường hoặc User Secrets, hoặc có độ dài nhỏ hơn 32 ký tự.");
            }

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey));

            // Đăng ký cả Cookie (cho Razor) và JWT (cho API/Fetch)
            services.AddAuthentication(options =>
            {
                // Mặc định cho Web MVC là Cookie
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
            {
                options.Cookie.Name = "ParishSessionCookie";
                options.LoginPath = "/Account/Login";
                options.AccessDeniedPath = "/Account/AccessDenied";
                options.ExpireTimeSpan = TimeSpan.FromDays(30);
                options.SlidingExpiration = true;
                options.Cookie.HttpOnly = true;             // Chống XSS đọc trộm Cookie
                options.Cookie.SameSite = SameSiteMode.Lax; // Cho phép chuyển hướng an toàn
                options.Cookie.SecurePolicy = ResolveCookieSecurePolicy(configuration, environment);

                // SEC-06 FIX: Kiểm tra trạng thái hoạt động và vai trò thực tế của User trong DB/Redis
                options.Events = new CookieAuthenticationEvents
                {
                    OnValidatePrincipal = async context =>
                    {
                        bool isValid = await ValidateUserPrincipalStateAsync(context.HttpContext, context.Principal);
                        if (!isValid)
                        {
                            context.RejectPrincipal();
                            await Microsoft.AspNetCore.Authentication.AuthenticationHttpContextExtensions.SignOutAsync(
                                context.HttpContext, CookieAuthenticationDefaults.AuthenticationScheme);
                        }
                    }
                };
            })
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.RequireHttpsMetadata = false; // Phù hợp chạy trong Docker/Proxy nội bộ
                options.SaveToken = true;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwtSettings["Issuer"],
                    ValidAudience = jwtSettings["Audience"],
                    IssuerSigningKey = key,
                    ClockSkew = TimeSpan.Zero
                };

                // SEC-02 FIX: Kiểm tra trạng thái khóa/thu hồi/đổi role của tài khoản trên mỗi request JWT (dùng chung cache auth:user_state:{userId})
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        bool isValid = await ValidateUserPrincipalStateAsync(context.HttpContext, context.Principal);
                        if (!isValid)
                        {
                            context.Fail("Tài khoản đã bị khóa, thu hồi hoặc thay đổi quyền truy cập.");
                        }
                    }
                };
            });

            // Cấu hình các Authorization Policies
            services.AddAuthorization(options =>
            {
                // SEC-01 FIX: Yêu cầu đăng nhập mặc định cho mọi endpoint không gắn [AllowAnonymous]
                options.FallbackPolicy = new AuthorizationPolicyBuilder()
                    .RequireAuthenticatedUser()
                    .Build();

                options.AddPolicy("RequireAdminOnly", policy =>
                    policy.RequireRole(UserRole.Admin));

                options.AddPolicy("RequireSpiritualDirector", policy =>
                    policy.RequireRole(UserRole.SpiritualDirector));

                options.AddPolicy("RequireExecutiveBoard", policy =>
                    policy.RequireRole(UserRole.ExecutiveBoard, UserRole.Admin));

                options.AddPolicy("RequireLeadership", policy =>
                    policy.RequireRole(UserRole.Admin, UserRole.SpiritualDirector, UserRole.ExecutiveBoard));

                options.AddPolicy("RequireStaff", policy =>
                    policy.RequireRole(
                        UserRole.Admin,
                        UserRole.SpiritualDirector,
                        UserRole.ExecutiveBoard,
                        UserRole.BranchHead,
                        UserRole.Teacher,
                        UserRole.ProbationaryTeacher));

                // TASK-02.1 (Phase 6): Nhận diện độc lập nhóm trực tiếp giảng dạy (GLV Chính thức & GLV Dự Bị)
                options.AddPolicy("RequireTeachingStaff", policy =>
                    policy.RequireRole(
                        UserRole.Teacher,
                        UserRole.ProbationaryTeacher));

                // TASK-02.1 (Phase 6): Phân tách nhóm có quyền GLV chính thức trở lên để sẵn sàng thu hẹp quyền Dự Bị ở các phase sau
                options.AddPolicy("RequireOfficialTeacher", policy =>
                    policy.RequireRole(
                        UserRole.Admin,
                        UserRole.SpiritualDirector,
                        UserRole.ExecutiveBoard,
                        UserRole.BranchHead,
                        UserRole.Teacher));
            });

            return services;
        }

        /// <summary>
        /// Thêm cấu hình chống CSRF toàn cục, lưu trữ bền vững Data Protection Key Ring và Cookie nghiêm ngặt
        /// </summary>
        /// <param name="services"></param>
        /// <returns></returns>
        internal static string ResolveDataProtectionKeysPath(IConfiguration? configuration, IHostEnvironment? environment)
        {
            var configuredPath = configuration?["Security:DataProtectionKeysPath"];
            if (!string.IsNullOrWhiteSpace(configuredPath))
            {
                return configuredPath.Trim();
            }

            if (!OperatingSystem.IsWindows() && environment != null && !environment.IsDevelopment())
            {
                return "/var/lib/parish-dataprotection-keys";
            }

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var baseDir = !string.IsNullOrWhiteSpace(localAppData) ? localAppData : Path.GetTempPath();
            return Path.Combine(baseDir, "ManagerStudentCaltholic", "dataprotection-keys");
        }

        public static IServiceCollection AddStrictSecurityConfigurations(
            this IServiceCollection services,
            IConfiguration? configuration = null,
            IHostEnvironment? environment = null)
        {
            // SEC-06 + Persistent Sessions: Lưu bền vững Data Protection Key Ring vào PostgreSQL (bảng "DataProtectionKeys")
            // để không bao giờ mất phiên đăng nhập khi recreate container/deploy/đổi VM. Filesystem chỉ đóng vai trò dự phòng + nguồn di trú 1 lần.
            var keysPath = ResolveDataProtectionKeysPath(configuration, environment);

            services.AddDataProtection()
                .SetApplicationName("ManagerStudentCaltholic")
                .SetDefaultKeyLifetime(TimeSpan.FromDays(90));

            services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(sp =>
                new ConfigureOptions<KeyManagementOptions>(options =>
                {
                    var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
                    IXmlRepository? fileFallback = null;
                    try
                    {
                        var keysDirectory = new DirectoryInfo(keysPath);
                        if (!keysDirectory.Exists)
                        {
                            keysDirectory.Create();
                        }

                        if (!OperatingSystem.IsWindows())
                        {
                            try
                            {
                                File.SetUnixFileMode(
                                    keysDirectory.FullName,
                                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                            }
                            catch
                            {
                                // Bỏ qua nếu filesystem/volume mount không hỗ trợ chmod
                            }
                        }

                        fileFallback = new FileSystemXmlRepository(keysDirectory, loggerFactory);
                    }
                    catch (Exception ex)
                    {
                        loggerFactory.CreateLogger("DataProtection")
                            .LogWarning(ex, "[DataProtection] Không thể khởi tạo thư mục dự phòng '{Path}', chỉ sử dụng PostgreSQL.", keysPath);
                    }

                    options.XmlRepository = new PostgresDataProtectionXmlRepository(
                        sp.GetRequiredService<IServiceScopeFactory>(),
                        loggerFactory.CreateLogger<PostgresDataProtectionXmlRepository>(),
                        fileFallback);
                }));

            // TASK-708: Tự động kiểm tra Anti-CSRF Token cho tất cả POST, PUT, DELETE
            services.AddControllersWithViews(options =>
            {
                options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
            });

            services.AddAntiforgery(options =>
            {
                options.Cookie.Name = "Parish-Antiforgery";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                // Giữ SameAsRequest ở AntiforgeryOptions để tránh DefaultAntiforgery.CheckSSLConfig ném InvalidOperationException (HTTP 500)
                // khi internal HTTP health probe (deploy.sh) gọi /Account/Login trên cổng 8080; cờ '; Secure' trên Production được ép bởi CookiePolicyOptions bên dưới.
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.HeaderName = "X-CSRF-TOKEN"; // Hỗ trợ Fetch / Ajax gửi qua Header
            });

            services.Configure<CookiePolicyOptions>(options =>
            {
                options.Secure = ResolveCookieSecurePolicy(configuration, environment);
            });

            return services;
        }

        internal static async Task<bool> ValidateUserPrincipalStateAsync(
            HttpContext httpContext,
            System.Security.Claims.ClaimsPrincipal? principal)
        {
            var userIdStr = principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!long.TryParse(userIdStr, out var userId))
            {
                return false;
            }

            var cacheService = httpContext.RequestServices.GetRequiredService<ICacheService>();
            var stateKey = CacheKeys.UserPrincipalState(userId);
            var user = await cacheService.GetAsync<CachedUserPrincipalState>(stateKey);

            if (user == null)
            {
                var dbContext = httpContext.RequestServices.GetRequiredService<ParishDbContext>();
                var dbUser = await dbContext.Users
                    .AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => new CachedUserPrincipalState
                    {
                        IsActive = u.IsActive,
                        Role = u.Role,
                        ManagedGradeLevel = u.ManagedGradeLevel,
                        LockoutEndUtc = u.LockoutEnd
                    })
                    .FirstOrDefaultAsync();

                if (dbUser == null || !dbUser.IsActive || (dbUser.LockoutEndUtc.HasValue && dbUser.LockoutEndUtc > DateTime.UtcNow))
                {
                    return false;
                }

                user = dbUser;
                // TASK-INF-08: Lưu đệm ngắn hạn 60 giây trạng thái xác thực phiên nhân sự để tránh truy vấn bảng Users trên mỗi lượt quét QR
                await cacheService.SetAsync(stateKey, user, TimeSpan.FromSeconds(60));
            }

            // 1. Nếu tài khoản bị khóa (IsActive = false) hoặc đang bị Lockout -> Từ chối ngay lập tức
            if (!user.IsActive || (user.LockoutEndUtc.HasValue && user.LockoutEndUtc > DateTime.UtcNow))
            {
                await cacheService.RemoveAsync(stateKey);
                return false;
            }

            // 2. Nếu Vai trò (Role) hoặc Khối phụ trách (ManagedGradeLevel) trong Principal lệch với DB -> Từ chối
            var currentRole = principal?.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
            var currentGrade = principal?.FindFirst("ManagedGradeLevel")?.Value ?? string.Empty;
            var dbGrade = user.ManagedGradeLevel ?? string.Empty;

            if (currentRole != user.Role || currentGrade != dbGrade)
            {
                await cacheService.RemoveAsync(stateKey);
                return false;
            }

            return true;
        }

        internal sealed class CachedUserPrincipalState
        {
            public bool IsActive { get; set; }
            public string Role { get; set; } = string.Empty;
            public string? ManagedGradeLevel { get; set; }
            public DateTime? LockoutEndUtc { get; set; }
        }
    }
}
