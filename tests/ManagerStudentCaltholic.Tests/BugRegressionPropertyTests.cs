using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using ManagerStudentCaltholic.Controllers;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Extensions;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.Enum;
using ManagerStudentCaltholic.Models.ViewModels;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ManagerStudentCaltholic.Tests;

/// <summary>
/// Deterministic Property-Based Regression Test Suite.
/// Turns every historical bug fix (security, timezone, grading, leap-year age, path traversal,
/// magic-byte upload spoofing, rate-limit IPv6 bypass, Redis fallback/LOH, >200-student search,
/// Dashboard SQL aggregation equivalence, cache invalidation, and formula bounds) into randomized
/// universal invariants verified across hundreds of seeded inputs per property.
/// </summary>
public class BugRegressionPropertyTests
{
    private const int DefaultTrials = 200;

    private static void ForAll(int seed, int trials, Action<Random, int> property)
    {
        var rng = new Random(seed);
        for (int i = 0; i < trials; i++)
        {
            try
            {
                property(rng, i);
            }
            catch (Exception ex)
            {
                throw new Xunit.Sdk.XunitException(
                    $"Property violated on seed={seed}, trial={i + 1}/{trials}: {ex.Message}", ex);
            }
        }
    }

    private static async Task ForAllAsync(int seed, int trials, Func<Random, int, Task> property)
    {
        var rng = new Random(seed);
        for (int i = 0; i < trials; i++)
        {
            try
            {
                await property(rng, i);
            }
            catch (Exception ex)
            {
                throw new Xunit.Sdk.XunitException(
                    $"Async property violated on seed={seed}, trial={i + 1}/{trials}: {ex.Message}", ex);
            }
        }
    }

    private static ParishDbContext CreateInMemoryContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<ParishDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ParishDbContext(options);
    }

    private static ClaimsPrincipal BuildPrincipal(long userId, string role, string username = "staff")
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

    // =========================================================================
    // 1. GRADES: Zero-division, negative weights & mandatory attendance column
    //    (Regressions: fb5ba69, FEAT-P6-02 Patch #7)
    // =========================================================================

    [Fact]
    public void Property_CalculateSemesterAverage_NeverDividesByZero_RespectsBoundsAndAttendanceRule()
    {
        var svc = new GradeCalculationService();

        ForAll(seed: 1001, trials: DefaultTrials, (rng, _) =>
        {
            int colCount = rng.Next(0, 9);
            bool requireAttendance = rng.Next(2) == 0;
            var configs = new List<GradeConfiguration>(colCount);
            var scores = new Dictionary<int, decimal?>();

            for (int c = 1; c <= colCount; c++)
            {
                int weight = rng.Next(-2, 6);
                string scoreType = rng.Next(5) == 0
                    ? GradeConfiguration.ScoreTypeAttendance
                    : "REGULAR";

                configs.Add(new GradeConfiguration
                {
                    Id = c,
                    WeightFactor = weight,
                    ScoreType = scoreType,
                    DisplayName = $"Col{c}"
                });

                if (rng.Next(4) != 0)
                {
                    scores[c] = Math.Round((decimal)rng.NextDouble() * 10m, 2);
                }
                else if (rng.Next(2) == 0)
                {
                    scores[c] = null;
                }
            }

            decimal? result = svc.CalculateSemesterAverage(scores, configs, requireAttendance);

            bool hasNegativeWeight = configs.Any(c => c.WeightFactor < 0);
            var attCols = configs.Where(c => c.ScoreType == GradeConfiguration.ScoreTypeAttendance && c.WeightFactor > 0).ToList();
            bool missingRequiredAttCol = requireAttendance && attCols.Count == 0;
            bool missingAttScore = attCols.Count > 0 && !attCols.Any(c => scores.TryGetValue(c.Id, out var v) && v.HasValue);

            var validPairs = configs
                .Where(c => c.WeightFactor > 0 && scores.TryGetValue(c.Id, out var v) && v.HasValue)
                .Select(c => (Weight: c.WeightFactor, Score: scores[c.Id]!.Value))
                .ToList();

            if (configs.Count == 0 || hasNegativeWeight || missingRequiredAttCol || missingAttScore || validPairs.Count == 0)
            {
                Assert.Null(result);
            }
            else
            {
                Assert.NotNull(result);
                decimal minScore = validPairs.Min(p => p.Score);
                decimal maxScore = validPairs.Max(p => p.Score);
                Assert.InRange(result!.Value, minScore - 0.01m, maxScore + 0.01m);

                decimal expected = Math.Round(
                    validPairs.Sum(p => p.Score * p.Weight) / validPairs.Sum(p => p.Weight),
                    2, MidpointRounding.AwayFromZero);
                Assert.Equal(expected, result.Value);
            }
        });
    }

    [Fact]
    public void Property_CalculateYearAverage_HandlesZeroNegativeWeights_AndPreservesBoundsAndIdentity()
    {
        var svc = new GradeCalculationService();

        ForAll(seed: 1002, trials: DefaultTrials, (rng, _) =>
        {
            decimal? hk1 = rng.Next(4) == 0 ? null : Math.Round((decimal)rng.NextDouble() * 10m, 2);
            decimal? hk2 = rng.Next(4) == 0 ? null : Math.Round((decimal)rng.NextDouble() * 10m, 2);
            int w1 = rng.Next(-3, 6);
            int w2 = rng.Next(-3, 6);

            decimal? avg = svc.CalculateYearAverage(hk1, hk2, w1, w2);

            if (w1 < 0 || w2 < 0 || w1 + w2 <= 0 || (!hk1.HasValue && !hk2.HasValue))
            {
                Assert.Null(avg);
                return;
            }

            Assert.NotNull(avg);
            if (hk1.HasValue && !hk2.HasValue)
            {
                Assert.Equal(hk1.Value, avg!.Value);
            }
            else if (!hk1.HasValue && hk2.HasValue)
            {
                Assert.Equal(hk2.Value, avg!.Value);
            }
            else
            {
                decimal lo = Math.Min(hk1!.Value, hk2!.Value);
                decimal hi = Math.Max(hk1.Value, hk2.Value);
                Assert.InRange(avg!.Value, lo - 0.01m, hi + 0.01m);
            }
        });
    }

    [Fact]
    public void Property_EvaluateGradeFormula_NeverCoercesNullToZero_AndGuardsDivisionByZero()
    {
        var svc = new GradeCalculationService();

        ForAll(seed: 1003, trials: 150, (rng, _) =>
        {
            decimal a = Math.Round((decimal)rng.NextDouble() * 10m, 2);
            decimal b = Math.Round((decimal)rng.NextDouble() * 10m, 2);

            // 1. Missing/null variable MUST return null (never coerce null -> 0.0)
            var withNull = new Dictionary<string, decimal?> { ["A"] = a, ["B"] = null };
            Assert.Null(svc.EvaluateGradeFormula("(A + B) / 2", withNull));

            var withMissing = new Dictionary<string, decimal?> { ["A"] = a };
            Assert.Null(svc.EvaluateGradeFormula("(A + B) / 2", withMissing));

            // 2. Division by zero MUST return null (never throw or NaN/Infinity)
            var divZero = new Dictionary<string, decimal?> { ["A"] = a, ["B"] = 0m };
            Assert.Null(svc.EvaluateGradeFormula("A / B", divZero));

            // 3. Valid weighted formula matches exact expected value
            var valid = new Dictionary<string, decimal?> { ["A"] = a, ["B"] = b };
            var res = svc.EvaluateGradeFormula("(A + B * 2) / 3", valid);
            Assert.NotNull(res);
            decimal expected = Math.Round((a + b * 2m) / 3m, 2, MidpointRounding.AwayFromZero);
            Assert.Equal(expected, res!.Value);
        });
    }

    [Fact]
    public void Property_CalculateAttendanceScore_IsMonotonicAndClampedAtMinScore()
    {
        var svc = new GradeCalculationService();

        ForAll(seed: 1004, trials: DefaultTrials, (rng, _) =>
        {
            var rule = new AttendanceScoreRule
            {
                BaseScore = 10m,
                MinScore = Math.Round((decimal)rng.NextDouble() * 3m, 2),
                PenaltyMassUnexcused = Math.Round((decimal)rng.NextDouble() * 2m, 2),
                PenaltyMassExcused = Math.Round((decimal)rng.NextDouble(), 2),
                PenaltyMassLate = Math.Round((decimal)rng.NextDouble() * 0.5m, 2),
                PenaltyClassUnexcused = Math.Round((decimal)rng.NextDouble() * 2m, 2),
                PenaltyClassExcused = Math.Round((decimal)rng.NextDouble(), 2),
                PenaltyClassLate = Math.Round((decimal)rng.NextDouble() * 0.5m, 2)
            };

            int a1 = rng.Next(0, 15), a2 = rng.Next(0, 15), a3 = rng.Next(0, 15);
            int a4 = rng.Next(0, 15), a5 = rng.Next(0, 15), a6 = rng.Next(0, 15);

            decimal s1 = svc.CalculateAttendanceScore(a1, a2, a3, a4, a5, a6, rule);
            decimal s2 = svc.CalculateAttendanceScore(a1 + 1, a2, a3, a4 + 1, a5, a6, rule);

            Assert.True(s1 >= rule.MinScore && s1 <= rule.BaseScore);
            Assert.True(s2 >= rule.MinScore && s2 <= s1);
        });
    }

    // =========================================================================
    // 2. AGE VALIDATION: 18-year leap-year Feb 29 boundary bug (5833152)
    // =========================================================================

    [Fact]
    public void Property_AgeValidation_IsMonotonicAndHandlesFeb29LeapYearsExactly()
    {
        int[] leapBirthYears = { 1996, 2000, 2004, 2008, 2012 };

        ForAll(seed: 1005, trials: 300, (rng, idx) =>
        {
            DateTime dob;
            if (idx % 3 == 0)
            {
                int year = leapBirthYears[rng.Next(leapBirthYears.Length)];
                dob = new DateTime(year, 2, 29);

                // .NET AddYears(18) on Feb 29 maps to Feb 28 in non-leap year:
                // Feb 27 is strictly 17 (false); Feb 28 & Mar 1 are 18 (true) — consistent across Helper & ViewModel!
                int target18Year = year + 18;
                Assert.False(AgeValidationHelper.IsAtLeastAge(dob, new DateTime(target18Year, 2, 27), 18));
                Assert.True(AgeValidationHelper.IsAtLeastAge(dob, new DateTime(target18Year, 2, 28), 18));
                Assert.True(AgeValidationHelper.IsAtLeastAge(dob, new DateTime(target18Year, 3, 1), 18));
                Assert.Equal(
                    AgeValidationHelper.CalculateAgeAtDate(dob, new DateTime(target18Year, 2, 28)),
                    StudentViewModel.CalculateAgeAtDate(dob, new DateTime(target18Year, 2, 28)));
            }
            else
            {
                int year = rng.Next(1990, 2022);
                int month = rng.Next(1, 13);
                int day = rng.Next(1, DateTime.DaysInMonth(year, month) + 1);
                dob = new DateTime(year, month, day);
            }

            var refDate = dob.AddDays(rng.Next(-500, 10000));
            var nextDay = refDate.AddDays(1);

            int ageToday = AgeValidationHelper.CalculateAgeAtDate(dob, refDate);
            int ageTomorrow = AgeValidationHelper.CalculateAgeAtDate(dob, nextDay);

            Assert.True(ageToday >= 0);
            Assert.True(ageTomorrow >= ageToday && ageTomorrow <= ageToday + 1);

            int minAge = rng.Next(1, 25);
            Assert.Equal(ageToday >= minAge, AgeValidationHelper.IsAtLeastAge(dob, refDate, minAge));
        });
    }

    // =========================================================================
    // 3. TIMEZONE: UTC+7 business-date drift in Linux containers
    //    (Regressions: 1184372, fb5ba69, ccca3f1)
    // =========================================================================

    [Fact]
    public void Property_VietnamTimeHelper_AlwaysPreservesExactUtcPlus7AndUtcMidnightKind()
    {
        ForAll(seed: 1006, trials: DefaultTrials, (rng, _) =>
        {
            var utc = new DateTime(
                rng.Next(2020, 2031),
                rng.Next(1, 13),
                rng.Next(1, 29),
                rng.Next(0, 24),
                rng.Next(0, 60),
                rng.Next(0, 60),
                DateTimeKind.Utc);

            var vn = VietnamTimeHelper.ToVietnamTime(utc);
            Assert.Equal(utc.AddHours(7).Ticks, vn.Ticks);

            var normalized = VietnamTimeHelper.NormalizeBusinessDateUtcKind(vn);
            Assert.Equal(DateTimeKind.Utc, normalized.Kind);
            Assert.Equal(TimeSpan.Zero, normalized.TimeOfDay);
            Assert.Equal(vn.Date, normalized.Date);
        });
    }

    // =========================================================================
    // 4. SELF-ACTION GUARD: Probationary teacher cannot self-mark attendance/grades
    //    (Regressions: 5833152, 1184372, 42fcf9b)
    // =========================================================================

    [Fact]
    public void Property_StaffSelfActionGuard_MatchesOnlyPositiveEqualIds()
    {
        ForAll(seed: 1007, trials: DefaultTrials, (rng, _) =>
        {
            long? linked = rng.Next(5) == 0 ? null : rng.Next(-50, 200);
            long target = rng.Next(3) == 0 && linked.HasValue ? linked.Value : rng.Next(-50, 200);

            bool actual = StaffSelfActionGuard.IsSelfStudentAction(linked, target);
            bool expected = linked.HasValue && linked.Value > 0 && target > 0 && linked.Value == target;

            Assert.Equal(expected, actual);
        });
    }

    // =========================================================================
    // 5. FILE UPLOAD SECURITY: Path traversal & magic-byte spoofing (ccca3f1)
    // =========================================================================

    [Fact]
    public void Property_TryResolveContainedPath_NeverEscapesRootDirectory()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ParishPropTestRoot"));
        var rootPrefix = root + Path.DirectorySeparatorChar;
        string[] escapingTokens = { "../", "..\\", "/../", "\\..\\", "\0", "../../etc/passwd", "C:\\Windows\\system.ini" };

        ForAll(seed: 1008, trials: 300, (rng, idx) =>
        {
            string input;
            bool mustReject = false;

            if (idx % 3 == 0)
            {
                if (rng.Next(6) == 0)
                {
                    input = "..";
                }
                else
                {
                    string tok = escapingTokens[rng.Next(escapingTokens.Length)];
                    input = rng.Next(2) == 0 ? $"{tok}file_{idx}.pdf" : $"sub/../../{tok}file_{idx}.jpg";
                }
                mustReject = true;
            }
            else if (idx % 3 == 1)
            {
                // Mixed traversal staying inside or escaping: must NEVER escape root if accepted
                input = rng.Next(2) == 0 ? $"sub/../file_{idx}.pdf" : $"/nested/dir/file_{idx}.jpg";
            }
            else
            {
                input = $"doc_{rng.Next(1, 99999)}.pdf";
            }

            bool ok = FileUploadSecurityHelper.TryResolveContainedPath(root, input, out var resolved);

            if (mustReject)
            {
                Assert.False(ok);
                Assert.Equal(string.Empty, resolved);
            }
            else if (ok)
            {
                Assert.StartsWith(rootPrefix, resolved, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain('\0', resolved);
            }
        });
    }

    [Fact]
    public async Task Property_ValidateStreamMagicBytes_AlwaysRestoresStreamPositionAndRejectsSpoofs()
    {
        string[] extensions = { ".jpg", ".png", ".pdf", ".xlsx", ".webp" };
        byte[][] spoofPayloads =
        {
            Encoding.UTF8.GetBytes("<script>alert(1)</script>"),
            Encoding.UTF8.GetBytes("<html><body>spoof</body></html>"),
            new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00 }, // PE/EXE MZ header
            Encoding.UTF8.GetBytes("#!/bin/sh\nrm -rf /")
        };

        await ForAllAsync(seed: 1009, trials: 150, async (rng, _) =>
        {
            string ext = extensions[rng.Next(extensions.Length)];
            byte[] payload = spoofPayloads[rng.Next(spoofPayloads.Length)];
            await using var ms = new MemoryStream(payload);
            ms.Position = 0;

            bool valid = await FileUploadSecurityHelper.ValidateStreamMagicBytesAsync(ms, ext);

            Assert.False(valid);
            Assert.Equal(0, ms.Position);
        });
    }

    // =========================================================================
    // 6. RATE LIMITER: IPv4-mapped IPv6 bypass normalization (456b53a)
    // =========================================================================

    [Fact]
    public void Property_GetClientIpKey_NormalizesIpv4MappedIpv6IdenticallyToIpv4()
    {
        ForAll(seed: 1010, trials: DefaultTrials, (rng, _) =>
        {
            var bytes = new byte[4];
            rng.NextBytes(bytes);
            var ipv4 = new IPAddress(bytes);
            var ipv6Mapped = ipv4.MapToIPv6();

            var ctx4 = new DefaultHttpContext();
            ctx4.Connection.RemoteIpAddress = ipv4;

            var ctx6 = new DefaultHttpContext();
            ctx6.Connection.RemoteIpAddress = ipv6Mapped;

            Assert.Equal(SecurityExtensions.GetClientIpKey(ctx4), SecurityExtensions.GetClientIpKey(ctx6));
        });
    }

    // =========================================================================
    // 7. REDIS CACHE SERVICE: Zero duplicate RAM on healthy Redis + UTF-8 roundtrip
    //    (Regressions: 42fcf9b, Perf Audit)
    // =========================================================================

    private sealed class InMemoryDistributedCacheDouble : IDistributedCache
    {
        public Dictionary<string, byte[]> Store { get; } = new(StringComparer.Ordinal);
        public bool ShouldThrow { get; set; }

        public byte[]? Get(string key) => ShouldThrow ? throw new TimeoutException("Redis down") : Store.GetValueOrDefault(key);
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult(Get(key));
        public void Refresh(string key) { }
        public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;
        public void Remove(string key) => Store.Remove(key);
        public Task RemoveAsync(string key, CancellationToken token = default) { Remove(key); return Task.CompletedTask; }
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
        {
            if (ShouldThrow) throw new TimeoutException("Redis down");
            Store[key] = value;
        }
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
        {
            Set(key, value, options);
            return Task.CompletedTask;
        }
    }

    private static void ResetRedisCircuit()
    {
        var field = typeof(RedisCacheService).GetField("_circuitOpenUntilTicks", BindingFlags.NonPublic | BindingFlags.Static);
        field?.SetValue(null, 0L);
    }

    [Fact]
    public async Task Property_RedisCacheService_RoundTripsVietnameseUtf8_AndNeverDuplicatesToMemoryWhenHealthy()
    {
        ResetRedisCircuit();
        try
        {
            var distributed = new InMemoryDistributedCacheDouble();
            using var memory = new MemoryCache(new MemoryCacheOptions());
            var svc = new RedisCacheService(distributed, memory, new ConfigurationBuilder().Build(), NullLogger<RedisCacheService>.Instance);

            string[] vnSamples = { "Giuse Nguyễn Văn Ân", "Maria Trần Thị Điệp", "Phêrô Lê Hoàng Đức", "Têrêsa Phạm Ngọc Ý" };

            await ForAllAsync(seed: 1011, trials: 60, async (rng, idx) =>
            {
                string key = $"prop:utf8:{idx}";
                string value = $"{vnSamples[rng.Next(vnSamples.Length)]} #{rng.Next(1, 99999)}";
                var ttl = TimeSpan.FromHours(rng.Next(1, 24));

                await svc.SetAsync(key, value, ttl);
                Assert.False(memory.TryGetValue(key, out _));

                var readBack = await svc.GetAsync<string>(key);
                Assert.Equal(value, readBack);
            });
        }
        finally
        {
            ResetRedisCircuit();
        }
    }

    // =========================================================================
    // 8. VIETNAMESE STRING HELPER: Zero-regex idempotency & Sacrament class detection
    //    (Regressions: Perf Audit & Code Deduplication)
    // =========================================================================

    [Fact]
    public void Property_RemoveDiacritics_IsIdempotentAndStrictlyLowerAsciiOrWhitespace()
    {
        const string alphabet = "aăâbcdđeêghiklmnoôơpqrstuưvxyAĂÂBCDĐEÊGHIKLMNOÔƠPQRSTUƯVXYáàảãạắằẳẵặấầẩẫậéèẻẽẹếềểễệóòỏõọốồổỗộớờởỡợúùủũụứừửữựýỳỷỹỵ0123456789 -_!@#$%^&*()";

        ForAll(seed: 1012, trials: 300, (rng, _) =>
        {
            int len = rng.Next(0, 60);
            var sb = new StringBuilder(len);
            for (int i = 0; i < len; i++)
                sb.Append(alphabet[rng.Next(alphabet.Length)]);

            string raw = sb.ToString();
            string once = VietnameseStringHelper.RemoveDiacritics(raw);
            string twice = VietnameseStringHelper.RemoveDiacritics(once);

            Assert.Equal(once, twice);
            foreach (char c in once)
            {
                Assert.True(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || char.IsWhiteSpace(c),
                    $"Unexpected char '{c}' (U+{(int)c:X4}) in normalized output '{once}'");
            }
        });
    }

    [Fact]
    public void Property_IsSacramentClass_DetectsAllSacramentVariantsAndRejectsRegularClasses()
    {
        string[] sacClasses = { "Rước Lễ 2A", "RL2B", "RL 2C", "Thêm Sức 3A", "TS3B", "TS 3C", "Bao Đồng 3A", "BĐ3B", "BD 3C", "Dự Bị 4A", "DB4" };
        string[] regularClasses = { "Khai Tâm 1A", "Khai Tâm 2B", "Rước Lễ 1A", "Thêm Sức 1A", "Thêm Sức 2B", "Bao Đồng 1A", "Bao Đồng 2B" };

        ForAll(seed: 1013, trials: 150, (rng, _) =>
        {
            string sac = sacClasses[rng.Next(sacClasses.Length)];
            if (rng.Next(2) == 0) sac = sac.ToLowerInvariant();
            if (rng.Next(2) == 0) sac = sac.ToUpperInvariant();
            Assert.True(VietnameseStringHelper.IsSacramentClass(sac, "Thêm Sức"));

            string reg = regularClasses[rng.Next(regularClasses.Length)];
            Assert.False(VietnameseStringHelper.IsSacramentClass(reg, "Khai Tâm"));
        });
    }

    // =========================================================================
    // 9. MOBILE DETECTION: Client Hints ?0 short-circuit & ?device= override
    // =========================================================================

    [Fact]
    public void Property_IsMobileDevice_RespectsQueryOverrideAndClientHintShortCircuit()
    {
        string[] userAgents =
        {
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/126.0.0.0",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) Mobile/15E148",
            "Mozilla/5.0 (Linux; Android 14; Pixel 8) Mobile Safari/537.36",
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) Safari/605.1.15"
        };

        ForAll(seed: 1014, trials: 150, (rng, _) =>
        {
            string ua = userAgents[rng.Next(userAgents.Length)];

            // 1. ?device=desktop ALWAYS false; ?device=mobile ALWAYS true
            var ctxDesktopQuery = new DefaultHttpContext();
            ctxDesktopQuery.Request.QueryString = new QueryString("?device=desktop");
            ctxDesktopQuery.Request.Headers.UserAgent = ua;
            ctxDesktopQuery.Request.Headers["Sec-CH-UA-Mobile"] = "?1";
            Assert.False(ctxDesktopQuery.Request.IsMobileDevice());

            var ctxMobileQuery = new DefaultHttpContext();
            ctxMobileQuery.Request.QueryString = new QueryString("?device=mobile");
            ctxMobileQuery.Request.Headers.UserAgent = ua;
            ctxMobileQuery.Request.Headers["Sec-CH-UA-Mobile"] = "?0";
            Assert.True(ctxMobileQuery.Request.IsMobileDevice());

            // 2. Without query override, Sec-CH-UA-Mobile ?0 / ?1 short-circuits deterministically
            var ctxHintDesktop = new DefaultHttpContext();
            ctxHintDesktop.Request.Headers["Sec-CH-UA-Mobile"] = "?0";
            ctxHintDesktop.Request.Headers.UserAgent = ua;
            Assert.False(ctxHintDesktop.Request.IsMobileDevice());

            var ctxHintMobile = new DefaultHttpContext();
            ctxHintMobile.Request.Headers["Sec-CH-UA-Mobile"] = "?1";
            ctxHintMobile.Request.Headers.UserAgent = ua;
            Assert.True(ctxHintMobile.Request.IsMobileDevice());
        });
    }

    // =========================================================================
    // 10. SYSTEM METRICS COLLECTOR: Exact counters & zero error-count drift
    // =========================================================================

    [Fact]
    public void Property_SystemMetricsCollector_MaintainsExactMonotonicCounters()
    {
        var collector = new SystemMetricsCollector();
        long expectedTotal = 0;
        long expectedErrors = 0;
        long expectedElapsed = 0;

        ForAll(seed: 1015, trials: 300, (rng, _) =>
        {
            int status = rng.Next(200, 600);
            long elapsed = rng.Next(0, 2000);

            collector.RecordHttpRequest(status, elapsed);
            expectedTotal++;
            expectedElapsed += elapsed;
            if (status >= 500) expectedErrors++;

            Assert.Equal(expectedTotal, collector.TotalRequests);
            Assert.Equal(expectedErrors, collector.TotalErrorResponses);
            Assert.Equal(Math.Round(expectedElapsed / (double)expectedTotal, 1), collector.AverageResponseTimeMs);
            Assert.True(collector.GetCurrentRequestsPerMinute() >= 0);
        });
    }

    // =========================================================================
    // 11. ATTENDANCE HYBRID FORMULA (PDF 2026-2027): Score bounds [0, 10] & monotonicity
    //     (Regressions: 1f11fbd, d0024c7, bcf90f2)
    // =========================================================================

    [Fact]
    public void Property_AttendanceHybridFormula_AlwaysBoundedZeroToTenAndMonotonicInBonus()
    {
        ForAll(seed: 1016, trials: DefaultTrials, (rng, _) =>
        {
            bool includeMass = rng.Next(2) == 0;
            var formula = AttendanceHybridFormulaDto.CreateParishStandard(weight: 2, includeSundayMass: includeMass);

            int classExcused = rng.Next(0, 15);
            int classUnexcused = rng.Next(0, 8);
            int massAbsent = rng.Next(0, 15);
            int thuPresent = rng.Next(0, 25);

            var baseResult = AttendanceHybridFormulaEngine.Calculate(new StudentAttendanceCountersDto
            {
                SundayClassAbsentExcused = classExcused,
                SundayClassAbsentUnexcused = classUnexcused,
                SundayMassAbsentExcused = massAbsent,
                ThursdayMassPresent = thuPresent
            }, formula);

            var moreThuBonus = AttendanceHybridFormulaEngine.Calculate(new StudentAttendanceCountersDto
            {
                SundayClassAbsentExcused = classExcused,
                SundayClassAbsentUnexcused = classUnexcused,
                SundayMassAbsentExcused = massAbsent,
                ThursdayMassPresent = thuPresent + 5
            }, formula);

            Assert.InRange(baseResult.SuggestedScore, 0m, 10m);
            Assert.InRange(moreThuBonus.SuggestedScore, 0m, 10m);
            Assert.True(moreThuBonus.SuggestedScore >= baseResult.SuggestedScore,
                $"Adding Thursday Mass sessions lowered score: {baseResult.SuggestedScore} -> {moreThuBonus.SuggestedScore}");
        });
    }

    // =========================================================================
    // 12. IN-APP POPUP: Never resolves empty background when default exists
    //     & strict priority ordering (b66091c, 560409d)
    // =========================================================================

    [Fact]
    public async Task Property_InAppPopupResolveBackground_NeverReturnsNullWhenDefaultExists_AndPriorityOrderHolds()
    {
        await using var db = CreateInMemoryContext(nameof(Property_InAppPopupResolveBackground_NeverReturnsNullWhenDefaultExists_AndPriorityOrderHolds));
        var svc = new InAppPopupService(db, new NoOpCache(), NullLogger<InAppPopupService>.Instance);
        string[] modes = { PopupBgScheduleMode.Auto, PopupBgScheduleMode.Weekly, PopupBgScheduleMode.Seasonal, PopupBgScheduleMode.RotateWeekly, PopupBgScheduleMode.DefaultOnly };

        ForAll(seed: 1017, trials: DefaultTrials, (rng, _) =>
        {
            var popup = new CachedPopupItemDto
            {
                Id = 1,
                Title = "Test",
                BgScheduleMode = modes[rng.Next(modes.Length)],
                DefaultBgCloudFileId = rng.Next(1, 500),
                IsActive = true,
                Schedules = new List<CachedPopupScheduleItemDto>
                {
                    new() { Id = 1, ScheduleType = PopupScheduleType.Weekly, IsoWeekNumber = rng.Next(1, 53), CloudFileId = 700, SortOrder = 1 },
                    new() { Id = 2, ScheduleType = PopupScheduleType.Seasonal, StartDate = new DateTime(2026, 12, 1), EndDate = new DateTime(2026, 12, 31), CloudFileId = 800, SortOrder = 2 }
                }
            };

            var randomVnTime = new DateTime(2026, rng.Next(1, 13), rng.Next(1, 29), rng.Next(0, 24), 0, 0);
            var resolved = svc.ResolveBackground(popup, randomVnTime);

            Assert.True(resolved.CloudFileId is > 0);
            Assert.False(string.IsNullOrWhiteSpace(resolved.BackgroundUrl));
        });

        Assert.True(PopupPriorityLevel.GetSortRank("CRITICAL") < PopupPriorityLevel.GetSortRank("HIGH"));
        Assert.True(PopupPriorityLevel.GetSortRank("HIGH") < PopupPriorityLevel.GetSortRank("MEDIUM"));
        Assert.True(PopupPriorityLevel.GetSortRank("MEDIUM") < PopupPriorityLevel.GetSortRank("LOW"));
    }

    // =========================================================================
    // 13. ATTENDANCE TIME HELPER: Sunday/Thursday windows never misclassify
    //     (Regressions: 1184372, 1b12c90)
    // =========================================================================

    [Fact]
    public void Property_AttendanceTimeHelper_ClassifiesEveryMinuteOfSundayAndThursdayConsistently()
    {
        var sunday = new DateTime(2026, 12, 27); // Sunday
        var thursday = new DateTime(2026, 12, 24); // Thursday

        ForAll(seed: 1018, trials: 200, (rng, _) =>
        {
            int minuteOfDay = rng.Next(0, 24 * 60);
            var time = TimeSpan.FromMinutes(minuteOfDay);

            // Sunday Mass window (06:20 - 08:20)
            var sunMorning = AttendanceTimeHelper.EvaluateCheckIn(sunday.Add(time), GradeLevel.KhaiTam);
            if (time >= new TimeSpan(6, 20, 0) && time <= new TimeSpan(8, 20, 0))
            {
                Assert.True(sunMorning.isMass);
                Assert.False(sunMorning.isClass);
                string expected = time < new TimeSpan(6, 35, 0) ? AttendanceStatus.LinedUp
                    : (time < new TimeSpan(7, 0, 0) ? AttendanceStatus.Present : AttendanceStatus.Late);
                Assert.Equal(expected, sunMorning.calculatedStatus);
            }
            else if (time >= new TimeSpan(8, 55, 0) && time <= new TimeSpan(11, 0, 0))
            {
                Assert.False(sunMorning.isMass);
                Assert.True(sunMorning.isClass);
            }

            // Thursday Mass window (17:30 - 19:30)
            var thuRes = AttendanceTimeHelper.EvaluateCheckIn(thursday.Add(time), GradeLevel.ThemSuc);
            bool inThuWindow = time >= new TimeSpan(17, 30, 0) && time <= new TimeSpan(19, 30, 0);
            Assert.Equal(inThuWindow, thuRes.isMass);
            Assert.False(thuRes.isClass);
        });
    }

    // =========================================================================
    // 14. FEATURE NAVIGATION SEASONAL RULES: CustomRange & Always invariants
    // =========================================================================

    [Fact]
    public void Property_FeatureNavigation_IsRuleInSeason_ExactBoundaryForAlwaysAndCustomRange()
    {
        ForAll(seed: 1019, trials: DefaultTrials, (rng, _) =>
        {
            var start = new DateTime(2026, 1, 1).AddDays(rng.Next(0, 300));
            var end = start.AddDays(rng.Next(0, 90));
            var today = new DateTime(2026, 1, 1).AddDays(rng.Next(0, 365));

            var alwaysRule = new FeaturePermissionRule { SeasonMode = FeatureSeasonMode.Always, IsEnabled = true };
            Assert.True(FeatureNavigationService.IsRuleInSeason(alwaysRule, null, today));

            var customRule = new FeaturePermissionRule
            {
                SeasonMode = FeatureSeasonMode.CustomRange,
                VisibleFromDate = start,
                VisibleToDate = end,
                IsEnabled = true
            };
            bool expected = today.Date >= start.Date && today.Date <= end.Date;
            Assert.Equal(expected, FeatureNavigationService.IsRuleInSeason(customRule, null, today));
        });
    }

    // =========================================================================
    // 15. STAFF QUICK LOOKUP >200 STUDENTS BUG FIX (Perf Audit)
    //     Old code did arbitrary Take(200) before diacritic matching!
    // =========================================================================

    [Fact]
    public async Task Property_StaffStudentLookup_FindsUnaccentedMatchesBeyond200Students()
    {
        await using var db = CreateInMemoryContext(nameof(Property_StaffStudentLookup_FindsUnaccentedMatchesBeyond200Students));
        var year = new AcademicYear { Id = 1, Name = "2026-2027", StartDate = new DateTime(2026, 9, 1), EndDate = new DateTime(2027, 6, 30), IsCurrent = true };
        var cls = new ClassRoom { Id = 1, Name = "Thêm Sức 1A", GradeLevel = GradeLevel.ThemSuc, AcademicYearId = 1 };
        db.AcademicYears.Add(year);
        db.Classes.Add(cls);

        for (int i = 1; i <= 250; i++)
        {
            db.Students.Add(new Student
            {
                Id = i,
                StudentCode = $"TS1A{i:D3}",
                ChristianName = "Giuse",
                FirstName = i >= 205 ? $"Đặng Đặc Biệt {i}" : $"Nguyễn Văn",
                LastName = $"Thứ {i}",
                Gender = "Nam",
                DateOfBirth = new DateTime(2014, 1, 1),
                IsActive = true
            });
            db.Enrollments.Add(new Enrollment { Id = i, StudentId = i, ClassRoomId = 1, AcademicYearId = 1 });
        }
        await db.SaveChangesAsync();

        var svc = new StaffStudentLookupService(db, new GradeCalculationService(), NullLogger<StaffStudentLookupService>.Instance);
        var admin = BuildPrincipal(1, UserRole.Admin, "admin");

        await ForAllAsync(seed: 1020, trials: 25, async (rng, _) =>
        {
            int targetIdx = rng.Next(205, 251);
            // Search WITHOUT Vietnamese diacritics for a student past row 200!
            var matches = await svc.SearchStudentsQuickAsync($"dang dac biet {targetIdx}", admin, 8);
            Assert.Contains(matches, m => m.StudentId == targetIdx);
        });
    }

    // =========================================================================
    // 16. DASHBOARD SQL AGGREGATION EQUIVALENCE (Perf Audit)
    //     Proves new SQL GroupBy matches brute-force reference calculation 100%
    // =========================================================================

    [Fact]
    public async Task Property_DashboardSqlAggregation_MatchesReferenceCalculationExactly()
    {
        string[] statuses =
        {
            AttendanceStatus.LinedUp,
            AttendanceStatus.Present,
            AttendanceStatus.Late,
            AttendanceStatus.AbsentPermitted,
            AttendanceStatus.AbsentUnpermitted
        };

        await ForAllAsync(seed: 1021, trials: 15, async (rng, trial) =>
        {
            await using var db = CreateInMemoryContext($"DashboardProp_{trial}");
            var year = new AcademicYear { Id = 1, Name = "2026-2027", StartDate = new DateTime(2026, 9, 1), EndDate = new DateTime(2027, 6, 30), IsCurrent = true };
            var cls = new ClassRoom { Id = 1, Name = "Thêm Sức 1A", GradeLevel = GradeLevel.ThemSuc, AcademicYearId = 1 };
            db.AcademicYears.Add(year);
            db.Classes.Add(cls);

            int studentCount = rng.Next(3, 10);
            for (int s = 1; s <= studentCount; s++)
            {
                db.Students.Add(new Student { Id = s, StudentCode = $"TS{s:D3}", ChristianName = "Giuse", FirstName = "A", LastName = $"{s}", DateOfBirth = new DateTime(2014, 1, 1), IsActive = true });
                db.Enrollments.Add(new Enrollment { Id = s, StudentId = s, ClassRoomId = 1, AcademicYearId = 1 });
            }

            var generatedAtts = new List<Attendance>();
            var startSun = new DateTime(2026, 10, 4); // Sunday
            for (int w = 0; w < 4; w++)
            {
                var sunDate = startSun.AddDays(w * 7);
                var thuDate = sunDate.AddDays(-3);
                foreach (var dt in new[] { sunDate, thuDate })
                {
                    for (int s = 1; s <= studentCount; s++)
                    {
                        string mSt = statuses[rng.Next(statuses.Length)];
                        bool mAtt = mSt is AttendanceStatus.LinedUp or AttendanceStatus.Present or AttendanceStatus.Late;
                        string cSt = dt.DayOfWeek == DayOfWeek.Sunday ? statuses[rng.Next(statuses.Length)] : AttendanceStatus.AbsentUnpermitted;
                        bool cAtt = dt.DayOfWeek == DayOfWeek.Sunday && cSt is AttendanceStatus.LinedUp or AttendanceStatus.Present or AttendanceStatus.Late;

                        var rec = new Attendance
                        {
                            EnrollmentId = s,
                            AttendanceDate = dt,
                            DayOfWeek = dt.DayOfWeek,
                            AttendedMass = mAtt,
                            MassStatus = mSt,
                            ClassAttended = cAtt,
                            ClassStatus = cSt
                        };
                        generatedAtts.Add(rec);
                        db.Attendances.Add(rec);
                    }
                }
            }
            await db.SaveChangesAsync();

            var controller = new DashboardController(db, NullLogger<DashboardController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = BuildPrincipal(1, UserRole.Admin, "admin") } }
            };

            var viewResult = Assert.IsType<ViewResult>(await controller.Index(1, "ALL", null));
            var vm = Assert.IsType<ExecutiveDashboardViewModel>(viewResult.Model);

            // Independent brute-force oracle
            var sunRecs = generatedAtts.Where(a => a.DayOfWeek == DayOfWeek.Sunday).ToList();
            var thuRecs = generatedAtts.Where(a => a.DayOfWeek == DayOfWeek.Thursday).ToList();
            int refLinedUp = generatedAtts.Count(a => a.AttendedMass && a.MassStatus == AttendanceStatus.LinedUp);
            int refUnperm = generatedAtts.Count(a => a.MassStatus == AttendanceStatus.AbsentUnpermitted || (a.DayOfWeek == DayOfWeek.Sunday && a.ClassStatus == AttendanceStatus.AbsentUnpermitted));

            double refSunMass = Math.Min(100.0, Math.Round(((sunRecs.Count(a => a.AttendedMass && (a.MassStatus == AttendanceStatus.Present || a.MassStatus == AttendanceStatus.LinedUp)) + sunRecs.Count(a => a.AttendedMass && a.MassStatus == AttendanceStatus.Late) * 0.8) / sunRecs.Count) * 100.0, 1));
            double refSunCls = Math.Min(100.0, Math.Round(((sunRecs.Count(a => a.ClassAttended && a.ClassStatus == AttendanceStatus.Present) + sunRecs.Count(a => a.ClassAttended && a.ClassStatus == AttendanceStatus.Late) * 0.8) / sunRecs.Count) * 100.0, 1));
            double refThuMass = Math.Min(100.0, Math.Round(((thuRecs.Count(a => a.AttendedMass && (a.MassStatus == AttendanceStatus.Present || a.MassStatus == AttendanceStatus.LinedUp)) + thuRecs.Count(a => a.AttendedMass && a.MassStatus == AttendanceStatus.Late) * 0.8) / thuRecs.Count) * 100.0, 1));

            Assert.Equal(refLinedUp, vm.TotalLinedUpCount);
            Assert.Equal(refUnperm, vm.TotalUnpermittedAbsentCount);
            Assert.Equal(refSunMass, vm.OverallSunMassRate);
            Assert.Equal(refSunCls, vm.OverallClassAttendanceRate);
            Assert.Equal(refThuMass, vm.OverallThuMassRate);
            Assert.Equal(Math.Round((refSunMass + refSunCls) / 2.0, 1), vm.CombinedParishAttendanceRate);
        });
    }

    // =========================================================================
    // 17. USERS / GOVERNANCE AUTH STATE CACHE INVALIDATION BUG FIX (Perf Audit)
    //     Toggling user status MUST immediately evict auth:user_state:{userId}
    // =========================================================================

    private sealed class RecordingCacheService : ICacheService
    {
        public HashSet<string> RemovedKeys { get; } = new(StringComparer.Ordinal);
        public bool IsRedisAvailable => true;
        public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) => Task.FromResult(default(T));
        public Task<Dictionary<string, T?>> GetManyAsync<T>(IEnumerable<string> keys, CancellationToken cancellationToken = default) => Task.FromResult(new Dictionary<string, T?>());
        public Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<T> GetOrSetAsync<T>(string key, Func<Task<T>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default) => factory();
        public Task RemoveAsync(string key, CancellationToken cancellationToken = default) { RemovedKeys.Add(key); return Task.CompletedTask; }
        public Task InvalidateAcademicYearsCacheAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateClassesCacheAsync(int academicYearId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateGradeConfigsCacheAsync(int academicYearId, string gradeLevel, int classId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateActivePopupCacheAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoOpCache : ICacheService
    {
        public bool IsRedisAvailable => false;
        public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) => Task.FromResult(default(T));
        public Task<Dictionary<string, T?>> GetManyAsync<T>(IEnumerable<string> keys, CancellationToken cancellationToken = default) => Task.FromResult(new Dictionary<string, T?>());
        public Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<T> GetOrSetAsync<T>(string key, Func<Task<T>> factory, TimeSpan? expiration = null, CancellationToken cancellationToken = default) => factory();
        public Task RemoveAsync(string key, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateAcademicYearsCacheAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateClassesCacheAsync(int academicYearId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateGradeConfigsCacheAsync(int academicYearId, string gradeLevel, int classId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task InvalidateActivePopupCacheAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoOpTokenService : ITokenService
    {
        public string GenerateAccessToken(User user) => "tok";
        public RefreshToken GenerateRefreshToken(long userId, string? ipAddress) => new();
        public Task<(bool Success, string? AccessToken, RefreshToken? NewRefreshToken, string Message)> RotateRefreshTokenAsync(string token, string? ipAddress)
            => Task.FromResult((false, (string?)null, (RefreshToken?)null, string.Empty));
        public Task<bool> RevokeTokenAsync(string token, string? ipAddress) => Task.FromResult(true);
        public Task<int> RevokeAllUserTokensAsync(long userId, string? ipAddress, string reason) => Task.FromResult(0);
    }

    [Fact]
    public async Task Property_UsersToggleStatus_AlwaysInvalidatesUserPrincipalStateCache()
    {
        await ForAllAsync(seed: 1022, trials: 30, async (rng, trial) =>
        {
            await using var db = CreateInMemoryContext($"ToggleUserCache_{trial}");
            long targetUserId = rng.Next(10, 10000);
            db.Users.Add(new User
            {
                Id = targetUserId,
                Username = $"glv_{targetUserId}",
                PasswordHash = "hash",
                FirstName = "GLV",
                Role = UserRole.Teacher,
                IsActive = rng.Next(2) == 0
            });
            await db.SaveChangesAsync();

            var cache = new RecordingCacheService();
            var controller = new UsersController(
                db,
                new PasswordHasherService(),
                NullLogger<UsersController>.Instance,
                new NoOpTokenService(),
                cache)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = BuildPrincipal(1, UserRole.Admin, "admin") }
                }
            };

            await controller.ToggleStatus(targetUserId);

            Assert.Contains(CacheKeys.UserPrincipalState(targetUserId), cache.RemovedKeys);
        });
    }

    // =========================================================================
    // 18. FORMAL INVARIANT REGRESSION SUITE (INV-D1/D2, G2/G3/G4/G6/G7, A1/A3, R1/R2, T1)
    //     Encodes every disproven counterexample from IMPLICIT-INVARIANTS-FORMAL-ANALYSIS.md
    //     as an executable property test verifying the invariant now HOLDS.
    // =========================================================================

    private sealed class NoOpStudentPlacementService : IStudentPlacementService
    {
        public Task<int?> DetermineBestClassForNewStudentAsync(int academicYearId, string gradeLevel, string gender) => Task.FromResult<int?>(null);
        public Task<Dictionary<long, int>> BatchAssignToTargetClassesAsync(List<long> studentIds, int targetYearId, string targetGradeLevel, string? preferredClassPrefix = null)
            => Task.FromResult(new Dictionary<long, int>());
    }

    [Fact]
    public void Property_INV_D1_EnrollmentModel_HasFilteredUniqueIndexOnStudentAndAcademicYear()
    {
        using var db = CreateInMemoryContext(nameof(Property_INV_D1_EnrollmentModel_HasFilteredUniqueIndexOnStudentAndAcademicYear));
        var entityType = db.Model.FindEntityType(typeof(Enrollment));
        Assert.NotNull(entityType);

        var uniqueIndex = entityType!.GetIndexes().FirstOrDefault(ix =>
            ix.IsUnique &&
            ix.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(Enrollment.StudentId), nameof(Enrollment.AcademicYearId) }));

        Assert.NotNull(uniqueIndex);
        Assert.Contains("IsDeleted", uniqueIndex!.GetFilter() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Property_INV_D2_SyncSaveChanges_EnforcesSoftDeleteAndUppercaseStudentCode()
    {
        ForAll(seed: 1023, trials: 20, (rng, trial) =>
        {
            using var db = CreateInMemoryContext($"SyncSoftDel_{trial}");
            string rawCode = $"  kt1a{rng.Next(1, 999):D3}  ";
            var student = new Student
            {
                Id = trial + 1,
                StudentCode = rawCode,
                ChristianName = "Maria",
                FirstName = "Nguyễn",
                LastName = "An",
                DateOfBirth = new DateTime(2016, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            };
            db.Students.Add(student);
            db.SaveChanges(); // Synchronous SaveChanges() must normalize StudentCode!

            Assert.Equal(rawCode.Trim().ToUpperInvariant(), student.StudentCode);

            db.Students.Remove(student);
            db.SaveChanges(); // Synchronous SaveChanges() must convert delete to soft-delete!

            var persisted = db.Students.IgnoreQueryFilters().Single(s => s.Id == student.Id);
            Assert.True(persisted.IsDeleted);
            Assert.NotNull(persisted.DeletedAt);
        });
    }

    [Fact]
    public void Property_INV_G2_ZeroWeightAttendanceColumn_CannotSatisfyRequireAttendanceColumn()
    {
        var svc = new GradeCalculationService();
        ForAll(seed: 1024, trials: DefaultTrials, (rng, _) =>
        {
            var configs = new List<GradeConfiguration>
            {
                new() { Id = 1, ScoreType = GradeConfiguration.ScoreTypeAttendance, WeightFactor = 0, DisplayName = "CC" },
                new() { Id = 2, ScoreType = "SEMESTER_EXAM", WeightFactor = rng.Next(1, 4), DisplayName = "Thi" }
            };
            var scores = new Dictionary<int, decimal?>
            {
                [1] = 0.0m,
                [2] = Math.Round((decimal)(rng.NextDouble() * 10.0), 2)
            };

            Assert.Null(svc.CalculateSemesterAverage(scores, configs, requireAttendanceColumn: true));
        });
    }

    [Fact]
    public void Property_INV_G3_EvaluateGradeFormula_OutputAlwaysClampedZeroToTen()
    {
        var svc = new GradeCalculationService();
        ForAll(seed: 1025, trials: DefaultTrials, (rng, _) =>
        {
            decimal a = Math.Round((decimal)(rng.NextDouble() * 10.0), 2);
            decimal b = Math.Round((decimal)(rng.NextDouble() * 10.0), 2);
            var scores = new Dictionary<string, decimal?> { ["A"] = a, ["B"] = b };

            var sum = svc.EvaluateGradeFormula("A + B", scores);
            var diff = svc.EvaluateGradeFormula("A - B", scores);

            Assert.NotNull(sum);
            Assert.InRange(sum!.Value, 0m, 10m);
            Assert.NotNull(diff);
            Assert.InRange(diff!.Value, 0m, 10m);
        });
    }

    [Fact]
    public void Property_INV_G4_AttendanceHybridFormula_GapTiersRemainMonotonic()
    {
        ForAll(seed: 1026, trials: 100, (rng, _) =>
        {
            // Deliberately construct tiers WITH GAPS (e.g., excused gap at 3, unexcused gap at 2, mass gap at 4)
            var formula = AttendanceHybridFormulaDto.CreateParishStandard(weight: 2, includeSundayMass: true);
            formula.ParishRule!.ClassRule.ExcusedTiers = new List<ClassExcusedTierDto>
            {
                new() { MinAbsent = 1, MaxAbsent = 2, Score = 9m },
                new() { MinAbsent = 4, MaxAbsent = 5, Score = 7m }
            };
            formula.ParishRule.ClassRule.UnexcusedTiers = new List<ClassUnexcusedTierDto>
            {
                new() { AbsentCount = 1, Score = 8m, RemindedScore = 8.5m },
                new() { AbsentCount = 3, Score = 4m, RemindedScore = 5m }
            };
            formula.ParishRule.SundayMassRule.Tiers = new List<SundayMassTierDto>
            {
                new() { MinEffective = 1, MaxEffective = 3, Score = 5m },
                new() { MinEffective = 5, MaxEffective = 10, Score = 10m }
            };
            formula.ParishRule.ThursdayBonusRule.Enabled = false;

            // Monotonically non-increasing in excused absences (0..8)
            decimal prevExcused = 10m;
            for (int e = 0; e <= 8; e++)
            {
                var r = AttendanceHybridFormulaEngine.Calculate(new StudentAttendanceCountersDto { SundayClassAbsentExcused = e }, formula);
                decimal sc = r.ClassAttendanceScore!.Value;
                Assert.True(sc <= prevExcused, $"Excused monotonicity violated at {e}: {prevExcused} -> {sc}");
                prevExcused = sc;
            }

            // Monotonically non-increasing in unexcused absences (0..6)
            decimal prevUnexcused = 10m;
            for (int u = 0; u <= 6; u++)
            {
                var r = AttendanceHybridFormulaEngine.Calculate(new StudentAttendanceCountersDto { SundayClassAbsentUnexcused = u }, formula);
                decimal sc = r.ClassAttendanceScore!.Value;
                Assert.True(sc <= prevUnexcused, $"Unexcused monotonicity violated at {u}: {prevUnexcused} -> {sc}");
                prevUnexcused = sc;
            }

            // Monotonically non-decreasing in effective Sunday Mass attendance (0..10)
            decimal prevMass = 0m;
            for (int linedUp = 0; linedUp <= 10; linedUp++)
            {
                var r = AttendanceHybridFormulaEngine.Calculate(new StudentAttendanceCountersDto { SundayMassLinedUp = linedUp }, formula);
                decimal sc = r.SundayMassAttendanceScore!.Value;
                Assert.True(sc >= prevMass, $"Sunday mass monotonicity violated at linedUp={linedUp}: {prevMass} -> {sc}");
                prevMass = sc;
            }
        });
    }

    [Fact]
    public async Task Property_INV_G6_CrossServiceEvaluationAgreement_AttendanceRateAndSacramentExamMatch()
    {
        string[] statuses =
        {
            AttendanceStatus.Present,
            AttendanceStatus.Late,
            AttendanceStatus.AbsentPermitted,
            AttendanceStatus.AbsentUnpermitted
        };

        await ForAllAsync(seed: 1027, trials: 15, async (rng, trial) =>
        {
            await using var db = CreateInMemoryContext($"CrossServiceEval_{trial}");
            var year = new AcademicYear { Id = 1, Name = "2026-2027", StartDate = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc), EndDate = new DateTime(2027, 6, 30, 0, 0, 0, DateTimeKind.Utc), IsCurrent = true };
            var cls = new ClassRoom { Id = 10, Name = "Rước Lễ 2A", GradeLevel = GradeLevel.RuocLe, AcademicYearId = 1 };
            var stu = new Student { Id = 100, StudentCode = $"RL2A{trial:D3}", ChristianName = "Maria", FirstName = "Trần", LastName = "An", DateOfBirth = new DateTime(2017, 1, 1, 0, 0, 0, DateTimeKind.Utc), IsActive = true };
            var enr = new Enrollment { Id = 1000, StudentId = 100, ClassRoomId = 10, AcademicYearId = 1 };

            var cfgHk1 = new GradeConfiguration { Id = 1, AcademicYearId = 1, GradeLevel = GradeLevel.RuocLe, Semester = 1, ScoreType = "SEMESTER_EXAM", DisplayName = "Thi HK1", WeightFactor = 1 };
            var cfgSac = new GradeConfiguration { Id = 2, AcademicYearId = 1, GradeLevel = GradeLevel.RuocLe, Semester = 2, ScoreType = "SACRAMENT_EXAM", DisplayName = "Khảo hạch", WeightFactor = 0, IsSacramentExam = true };

            db.AcademicYears.Add(year);
            db.Classes.Add(cls);
            db.Students.Add(stu);
            db.Enrollments.Add(enr);
            db.GradeConfigurations.AddRange(cfgHk1, cfgSac);
            db.GradeRecords.Add(new GradeRecord { Id = 1, EnrollmentId = 1000, GradeConfigurationId = 1, Score = 8.0m });
            // Intentionally leave Sacrament Exam NULL on half the trials to verify all 3 services reject missing exam!
            bool hasSacExam = trial % 2 == 0;
            if (hasSacExam)
            {
                db.GradeRecords.Add(new GradeRecord { Id = 2, EnrollmentId = 1000, GradeConfigurationId = 2, Score = 7.5m });
            }

            var startSun = new DateTime(2026, 10, 4, 0, 0, 0, DateTimeKind.Utc);
            for (int w = 0; w < 8; w++)
            {
                string mSt = statuses[rng.Next(statuses.Length)];
                string cSt = statuses[rng.Next(statuses.Length)];
                db.Attendances.Add(new Attendance
                {
                    EnrollmentId = 1000,
                    AttendanceDate = startSun.AddDays(w * 7),
                    DayOfWeek = DayOfWeek.Sunday,
                    AttendedMass = mSt is AttendanceStatus.Present or AttendanceStatus.Late,
                    MassStatus = mSt,
                    ClassAttended = cSt is AttendanceStatus.Present or AttendanceStatus.Late,
                    ClassStatus = cSt
                });
            }
            await db.SaveChangesAsync();

            var gradeSvc = new GradeCalculationService();
            var classEval = new ClassEvaluationService(db, gradeSvc, NullLogger<ClassEvaluationService>.Instance);
            var sacEval = new SacramentEvaluationService(db, gradeSvc, NullLogger<SacramentEvaluationService>.Instance);
            var promoEval = new PromotionEvaluationService(db, gradeSvc, new NoOpStudentPlacementService());

            var sheet = await classEval.BuildEvaluationSheetAsync(10);
            var sacVm = await sacEval.EvaluateCandidatesAsync(1, GradeLevel.RuocLe, 10, (int)SacramentTypeEnum.FirstCommunion, 5.0m, 80.0, true, 5.0m);
            var promoList = await promoEval.EvaluateClassEligibilityAsync(10, 1);

            var rClass = Assert.Single(sheet.Students);
            var rSac = Assert.Single(sacVm.Candidates);
            var rPromo = Assert.Single(promoList);

            Assert.Equal(rClass.CombinedAttendanceRate, rSac.CombinedAttendanceRate);
            Assert.Equal(rClass.CombinedAttendanceRate, rPromo.AttendanceRate);
            Assert.Equal(rClass.YearAvg, rSac.YearAverage);
            Assert.Equal(rClass.YearAvg, rPromo.YearAverage);
            Assert.Equal(rClass.IsAutoEligible, rSac.IsSystemEligible);
            Assert.Equal(rClass.IsAutoEligible, rPromo.IsPromoted);

            if (!hasSacExam)
            {
                Assert.False(rClass.IsAutoEligible);
                Assert.False(rSac.IsSystemEligible);
                Assert.False(rPromo.IsPromoted);
            }
        });
    }

    [Fact]
    public void Property_INV_G7_PromotionProgression_MatchesParishGradeStructure()
    {
        using var db = CreateInMemoryContext(nameof(Property_INV_G7_PromotionProgression_MatchesParishGradeStructure));
        var svc = new PromotionEvaluationService(db, new GradeCalculationService(), new NoOpStudentPlacementService());

        Assert.Equal(("Thêm Sức", "Thêm Sức 1", false), svc.ResolveProgressionTarget("Rước Lễ 2A", GradeLevel.RuocLe, null));
        Assert.Equal(("Bao Đồng", "Bao Đồng 1", false), svc.ResolveProgressionTarget("Thêm Sức 3B", GradeLevel.ThemSuc, null));
        Assert.Equal(("Dự Bị", "Dự Bị 1", false), svc.ResolveProgressionTarget("Bao Đồng 3A", GradeLevel.BaoDong, null));
        Assert.Equal((GradeLevel.DuBi, "Dự Bị 3", false), svc.ResolveProgressionTarget("Dự Bị 2A", GradeLevel.DuBi, null));
        Assert.Equal(("Vào Đời", "Vào Đời", true), svc.ResolveProgressionTarget("Dự Bị 4A", GradeLevel.DuBi, null));
    }

    [Fact]
    public async Task Property_INV_A1_BatchDeactivateTeachers_BlocksExecBoardPeerKillAndSelfDeactivation()
    {
        await ForAllAsync(seed: 1028, trials: 20, async (rng, trial) =>
        {
            await using var db = CreateInMemoryContext($"BatchDeactivate_{trial}");
            var execCaller = new User { Id = 10, Username = "exec_caller", PasswordHash = "h", FirstName = "A", Role = UserRole.ExecutiveBoard, IsActive = true };
            var execPeer = new User { Id = 11, Username = "exec_peer", PasswordHash = "h", FirstName = "B", Role = UserRole.ExecutiveBoard, IsActive = true };
            var adminUser = new User { Id = 12, Username = "admin1", PasswordHash = "h", FirstName = "C", Role = UserRole.Admin, IsActive = true };
            var teacher = new User { Id = 13, Username = $"glv_{trial}", PasswordHash = "h", FirstName = "D", Role = UserRole.Teacher, IsActive = true };
            db.Users.AddRange(execCaller, execPeer, adminUser, teacher);
            await db.SaveChangesAsync();

            var cache = new RecordingCacheService();
            var controller = new UsersController(db, new PasswordHasherService(), NullLogger<UsersController>.Instance, new NoOpTokenService(), cache)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = BuildPrincipal(execCaller.Id, UserRole.ExecutiveBoard, execCaller.Username) }
                }
            };

            await controller.BatchDeactivateTeachers(new BatchDeactivateTeachersRequestDto
            {
                UserIds = new List<long> { execCaller.Id, execPeer.Id, adminUser.Id, teacher.Id },
                Reason = "test"
            });

            Assert.True((await db.Users.FindAsync(execCaller.Id))!.IsActive);
            Assert.True((await db.Users.FindAsync(execPeer.Id))!.IsActive);
            Assert.True((await db.Users.FindAsync(adminUser.Id))!.IsActive);
            Assert.False((await db.Users.FindAsync(teacher.Id))!.IsActive);
            Assert.Contains(CacheKeys.UserPrincipalState(teacher.Id), cache.RemovedKeys);
            Assert.DoesNotContain(CacheKeys.UserPrincipalState(execPeer.Id), cache.RemovedKeys);
        });
    }

    [Fact]
    public async Task Property_INV_R1_And_INV_R2_StudentCodeNeverReusesHistoricalCode_AndSuffixAlwaysFourDigitsInjective()
    {
        await using var db = CreateInMemoryContext(nameof(Property_INV_R1_And_INV_R2_StudentCodeNeverReusesHistoricalCode_AndSuffixAlwaysFourDigitsInjective));
        db.StudentCodeHistories.Add(new StudentCodeHistory
        {
            Id = 1,
            StudentId = 999,
            SourceAcademicYearId = 1,
            TargetAcademicYearId = 2,
            OriginalCode = "TS3A001",
            ArchivedYearCode = "TS3A001_2526",
            NewCode = "BD1A001"
        });
        await db.SaveChangesAsync();

        var gen = new StudentCodeGenerator(db);
        var rollover = new StudentCodeRolloverService(db, gen, NullLogger<StudentCodeRolloverService>.Instance);

        // INV-R1: Must skip historical TS3A001 and allocate TS3A002
        var nextCode = await gen.GenerateOrValidateStudentCodeAsync("Thêm Sức 3A");
        Assert.Equal("TS3A002", nextCode);

        // INV-R2: BuildAcademicYearSuffix always returns 4 digits; AppendOldYearSuffix preserves non-year _1234
        string[] yearNames = { "2025-2026", "2026 - 2027", "NK26", "2026", "", "abc" };
        foreach (var y in yearNames)
        {
            var suffix = rollover.BuildAcademicYearSuffix(y);
            Assert.Matches(@"^\d{4}$", suffix);

            var c1 = rollover.AppendOldYearSuffix("KT1A", y);
            var c2 = rollover.AppendOldYearSuffix("KT1A_1234", y);
            Assert.NotEqual(c1, c2);
            // Idempotent when called twice for same year
            Assert.Equal(c1, rollover.AppendOldYearSuffix(c1, y));
        }
    }

    [Fact]
    public void Property_INV_T1_NormalizeBusinessDateUtcKind_MatchesVietnamCalendarDayForAllUtcTimestamps()
    {
        ForAll(seed: 1029, trials: 200, (rng, _) =>
        {
            var baseUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                .AddDays(rng.Next(0, 365))
                .AddHours(rng.Next(0, 24))
                .AddMinutes(rng.Next(0, 60))
                .AddSeconds(rng.Next(1, 60)); // non-midnight UTC timestamp

            var normalized = VietnamTimeHelper.NormalizeBusinessDateUtcKind(baseUtc);
            var expectedVnDate = VietnamTimeHelper.ToVietnamTime(baseUtc).Date;

            Assert.Equal(DateTimeKind.Utc, normalized.Kind);
            Assert.Equal(TimeSpan.Zero, normalized.TimeOfDay);
            Assert.Equal(expectedVnDate, normalized.Date);

            // Idempotence: already-normalized midnight UTC business date must NOT shift again
            Assert.Equal(normalized, VietnamTimeHelper.NormalizeBusinessDateUtcKind(normalized));
        });
    }
}
