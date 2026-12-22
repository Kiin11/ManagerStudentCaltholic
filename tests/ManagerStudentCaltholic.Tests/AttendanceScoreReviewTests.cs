using System.Security.Claims;
using ManagerStudentCaltholic.Controllers;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.ViewModels;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ManagerStudentCaltholic.Tests;

public class AttendanceScoreReviewTests
{
    private readonly GradeCalculationService _gradeCalc = new();

    private static ParishDbContext CreateInMemoryContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<ParishDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new ParishDbContext(options);
    }

    private static RedisAttendanceReviewService CreateInMemoryRedisReviewService()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        return new RedisAttendanceReviewService(config, NullLogger<RedisAttendanceReviewService>.Instance);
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

    [Fact]
    public void HybridFormulaEngine_BestSingleMatch_PreventsDoubleCountingAndClampsToZero()
    {
        var formula = new AttendanceHybridFormulaDto
        {
            BaseScore = 8.0m,
            MinScore = 0.0m,
            MaxScore = 10.0m,
            RoundingDecimals = 1,
            Criteria = new List<AttendanceFormulaCriterionDto>
            {
                new()
                {
                    Id = "thursday_mass",
                    Label = "Đi lễ Thứ 5",
                    Enabled = true,
                    PerSessionRules = new List<AttendancePerSessionRuleDto>
                    {
                        new() { Enabled = true, TargetStatus = "PRESENT", Operation = "ADD", PointsPerSession = 0.1m }
                    },
                    ConditionalRules = new AttendanceConditionalRuleGroupDto
                    {
                        Enabled = true,
                        TargetStatus = "PRESENT",
                        MatchMode = AttendanceFormulaMatchModes.BestSingleMatch,
                        Conditions = new List<AttendanceConditionItemDto>
                        {
                            new() { Operator = "GREATER_THAN", Value = 3, Operation = "ADD", Points = 0.5m },
                            new() { Operator = "GREATER_THAN", Value = 5, Operation = "ADD", Points = 1.0m }
                        }
                    }
                },
                new()
                {
                    Id = "sunday_class",
                    Label = "Học Giáo lý CN",
                    Enabled = true,
                    PerSessionRules = new List<AttendancePerSessionRuleDto>
                    {
                        new() { Enabled = true, TargetStatus = "ABSENT_UNEXCUSED", Operation = "SUBTRACT", PointsPerSession = 0.5m }
                    }
                }
            }
        };

        // 6 Thursday masses -> +0.6 (per session) + 1.0 (BEST_SINGLE_MATCH, not 1.5!) = +1.6 -> 8.0 + 1.6 = 9.6
        var goodCounters = new StudentAttendanceCountersDto { ThursdayMassPresent = 6, SundayClassAbsentUnexcused = 0 };
        var goodResult = AttendanceHybridFormulaEngine.Calculate(goodCounters, formula);
        Assert.Equal(9.6m, goodResult.SuggestedScore);
        Assert.False(goodResult.WasClampedToZero);

        // 30 unexcused absences -> 8.0 - 15.0 = -7.0 -> clamped strictly to 0.0
        var heavyAbsent = new StudentAttendanceCountersDto { ThursdayMassPresent = 0, SundayClassAbsentUnexcused = 30 };
        var zeroResult = AttendanceHybridFormulaEngine.Calculate(heavyAbsent, formula);
        Assert.Equal(0.0m, zeroResult.SuggestedScore);
        Assert.True(zeroResult.WasClampedToZero);
    }

    [Fact]
    public void HybridFormulaEngine_FirstMatchOverlap_IsRejected_AndLessThanEmitsZeroWarning()
    {
        var overlapping = new AttendanceHybridFormulaDto
        {
            BaseScore = 10.0m,
            Criteria = new List<AttendanceFormulaCriterionDto>
            {
                new()
                {
                    Id = "sunday_mass",
                    Label = "Đi lễ Chúa Nhật",
                    Enabled = true,
                    ConditionalRules = new AttendanceConditionalRuleGroupDto
                    {
                        Enabled = true,
                        TargetStatus = "PRESENT",
                        MatchMode = AttendanceFormulaMatchModes.FirstMatch,
                        Conditions = new List<AttendanceConditionItemDto>
                        {
                            new() { Operator = "BETWEEN", MinValue = 1, MaxValue = 4, Operation = "ADD", Points = 0.5m },
                            new() { Operator = "BETWEEN", MinValue = 3, MaxValue = 6, Operation = "ADD", Points = 1.0m }
                        }
                    }
                }
            }
        };

        var (validOverlap, errOverlap, _) = AttendanceHybridFormulaEngine.ValidateFormula(overlapping);
        Assert.False(validOverlap);
        Assert.NotNull(errOverlap);

        var withLessThan = new AttendanceHybridFormulaDto
        {
            BaseScore = 10.0m,
            Criteria = new List<AttendanceFormulaCriterionDto>
            {
                new()
                {
                    Id = "sunday_mass",
                    Label = "Đi lễ Chúa Nhật",
                    Enabled = true,
                    ConditionalRules = new AttendanceConditionalRuleGroupDto
                    {
                        Enabled = true,
                        TargetStatus = "PRESENT",
                        MatchMode = AttendanceFormulaMatchModes.BestSingleMatch,
                        Conditions = new List<AttendanceConditionItemDto>
                        {
                            new() { Operator = "LESS_THAN", Value = 2, Operation = "SUBTRACT", Points = 0.5m }
                        }
                    }
                }
            }
        };

        var (validLt, _, warnings) = AttendanceHybridFormulaEngine.ValidateFormula(withLessThan);
        Assert.True(validLt);
        Assert.NotEmpty(warnings);
        Assert.Contains("0 buổi", warnings[0]);
    }

    [Fact]
    public void CalculateSemesterAverage_RequireAttendanceColumn_ReturnsNullWhenMissingOrNull_AndComputesWhenZeroOrPresent()
    {
        var configsWithoutAttendance = new List<GradeConfiguration>
        {
            new() { Id = 1, Semester = 1, ScoreType = "15_MIN", WeightFactor = 1, DisplayName = "15p" },
            new() { Id = 2, Semester = 1, ScoreType = "SEMESTER_EXAM", WeightFactor = 3, DisplayName = "Thi" }
        };
        var scoresNoAtt = new Dictionary<int, decimal?> { [1] = 8.0m, [2] = 9.0m };

        // Thiếu cột Chuyên cần -> không tính ĐTB HK
        Assert.Null(_gradeCalc.CalculateSemesterAverage(scoresNoAtt, configsWithoutAttendance, requireAttendanceColumn: true));

        var configsWithAttendance = new List<GradeConfiguration>(configsWithoutAttendance)
        {
            new() { Id = 3, Semester = 1, ScoreType = GradeConfiguration.ScoreTypeAttendance, WeightFactor = 1, DisplayName = "Chuyên cần" }
        };

        // Có cột Chuyên cần nhưng giá trị NULL -> không tính ĐTB HK (tuyệt đối không tự coi NULL là 0.0)
        var scoresNullAtt = new Dictionary<int, decimal?> { [1] = 8.0m, [2] = 9.0m, [3] = null };
        Assert.Null(_gradeCalc.CalculateSemesterAverage(scoresNullAtt, configsWithAttendance, requireAttendanceColumn: true));

        // Giá trị Chuyên cần tường minh = 0.0 -> tính ĐTB: (8*1 + 9*3 + 0*1) / 5 = 35 / 5 = 7.00
        var scoresZeroAtt = new Dictionary<int, decimal?> { [1] = 8.0m, [2] = 9.0m, [3] = 0.0m };
        Assert.Equal(7.00m, _gradeCalc.CalculateSemesterAverage(scoresZeroAtt, configsWithAttendance, requireAttendanceColumn: true));

        // Giá trị Chuyên cần = 10.0 -> tính ĐTB: (8*1 + 9*3 + 10*1) / 5 = 45 / 5 = 9.00
        var scoresFullAtt = new Dictionary<int, decimal?> { [1] = 8.0m, [2] = 9.0m, [3] = 10.0m };
        Assert.Equal(9.00m, _gradeCalc.CalculateSemesterAverage(scoresFullAtt, configsWithAttendance, requireAttendanceColumn: true));
    }

    [Fact]
    public async Task RedisAttendanceReviewService_KeyFormat_Ttl12h_AndStrictScopeIsolation()
    {
        Assert.Equal(TimeSpan.FromHours(12), RedisAttendanceReviewService.ReviewTtl);
        Assert.Equal(
            "dryrun:score:2026:HK1:12:45:1045",
            RedisAttendanceReviewService.BuildDryRunScoreKey(2026, 1, 12, 45, 1045));
        Assert.Equal(
            "dryrun:meta:2026:HK2:12:45",
            RedisAttendanceReviewService.BuildDryRunMetaKey(2026, 2, 12, 45));
        Assert.Equal(
            "draft:attendance_score:2026:HK1:12:45:1045",
            RedisAttendanceReviewService.BuildDraftScoreKey(2026, 1, 12, 45, 1045));

        using var redis = CreateInMemoryRedisReviewService();

        await redis.SaveReviewItemAsync(new RedisAttendanceReviewItemDto
        {
            AcademicYearId = 2026, Semester = "HK1", ClassId = 12, UserId = 45, StudentId = 1001, FinalDryRunScore = 9.0m
        }, isDryRun: true);

        await redis.SaveReviewItemAsync(new RedisAttendanceReviewItemDto
        {
            AcademicYearId = 2026, Semester = "HK2", ClassId = 12, UserId = 45, StudentId = 1001, FinalDryRunScore = 8.0m
        }, isDryRun: true);

        await redis.SaveReviewItemAsync(new RedisAttendanceReviewItemDto
        {
            AcademicYearId = 2026, Semester = "HK1", ClassId = 12, UserId = 45, StudentId = 1001, FinalDryRunScore = 7.5m
        }, isDryRun: false);

        // Xóa Dry-run HK1 không được làm mất Dry-run HK2 hay Draft HK1
        await redis.ClearSessionAsync(2026, 1, 12, 45, isDryRun: true);

        Assert.Empty(await redis.GetReviewQueueAsync(2026, 1, 12, 45, isDryRun: true));
        Assert.Single(await redis.GetReviewQueueAsync(2026, 2, 12, 45, isDryRun: true));
        Assert.Single(await redis.GetReviewQueueAsync(2026, 1, 12, 45, isDryRun: false));
    }

    [Fact]
    public void ConvertVietnamDateBoundsToUtc_MatchesExactUtcPlus7Boundaries()
    {
        var (startUtc, endUtc) = AttendanceScoreReviewService.ConvertVietnamDateBoundsToUtc(
            new DateTime(2026, 9, 1),
            new DateTime(2027, 1, 15));

        Assert.Equal(new DateTime(2026, 8, 31, 17, 0, 0, DateTimeKind.Utc), startUtc);
        Assert.Equal(new DateTime(2027, 1, 15, 16, 59, 59, 999, DateTimeKind.Utc), endUtc);
    }

    [Fact]
    public async Task Authorization_CrossClassTransfer_AndCommitWorkflow_EnforceAllRules()
    {
        await using var db = CreateInMemoryContext(nameof(Authorization_CrossClassTransfer_AndCommitWorkflow_EnforceAllRules));
        using var redis = CreateInMemoryRedisReviewService();

        var year = new AcademicYear { Id = 1, Name = "2026-2027", StartDate = new DateTime(2026, 9, 1), EndDate = new DateTime(2027, 5, 31), IsCurrent = true };
        var classA = new ClassRoom { Id = 10, Name = "Bao Đồng 1", GradeLevel = GradeLevel.BaoDong, AcademicYearId = 1, IsGradeLocked = false };
        var classB = new ClassRoom { Id = 11, Name = "Bao Đồng 2", GradeLevel = GradeLevel.BaoDong, AcademicYearId = 1, IsGradeLocked = false };

        var headTeacher = new User { Id = 50, Username = "head1", PasswordHash = "x", FirstName = "Head", Role = UserRole.Teacher, IsActive = true };
        var memberTeacher = new User { Id = 51, Username = "member1", PasswordHash = "x", FirstName = "Member", Role = UserRole.Teacher, IsActive = true };
        var adminUser = new User { Id = 52, Username = "admin1", PasswordHash = "x", FirstName = "Admin", Role = UserRole.Admin, IsActive = true };

        var student = new Student
        {
            Id = 500, StudentCode = "BD1001", ChristianName = "Giuse", FirstName = "Nguyễn Văn", LastName = "An",
            DateOfBirth = new DateTime(2012, 1, 1), IsActive = true
        };

        // Học sinh từng học lớp B đầu HK1 rồi chuyển sang lớp A giữa HK1
        var oldEnrollmentB = new Enrollment { Id = 9001, StudentId = 500, ClassRoomId = 11, AcademicYearId = 1 };
        var currentEnrollmentA = new Enrollment { Id = 9002, StudentId = 500, ClassRoomId = 10, AcademicYearId = 1 };

        db.AcademicYears.Add(year);
        db.Classes.AddRange(classA, classB);
        db.Users.AddRange(headTeacher, memberTeacher, adminUser);
        db.ClassTeachers.AddRange(
            new ClassTeacher { Id = 1, ClassRoomId = 10, AcademicYearId = 1, UserId = 50, TeacherName = "Head", RoleInClass = "HEAD" },
            new ClassTeacher { Id = 2, ClassRoomId = 10, AcademicYearId = 1, UserId = 51, TeacherName = "Member", RoleInClass = "MEMBER" }
        );
        db.Students.Add(student);
        db.Enrollments.AddRange(oldEnrollmentB, currentEnrollmentA);
        db.Attendances.AddRange(
            // Buổi đi Lễ Thứ 5 ở lớp cũ B (trong học kỳ 1)
            new Attendance { Id = 1, EnrollmentId = 9001, AttendanceDate = new DateTime(2026, 9, 10, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Thursday, AttendedMass = true, MassStatus = AttendanceStatus.Present },
            // Buổi đi Lễ & Học Chúa Nhật ở lớp mới A
            new Attendance { Id = 2, EnrollmentId = 9002, AttendanceDate = new DateTime(2026, 10, 4, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Sunday, AttendedMass = true, MassStatus = AttendanceStatus.Present, ClassAttended = true, ClassStatus = AttendanceStatus.Present }
        );
        await db.SaveChangesAsync();

        var service = new AttendanceScoreReviewService(db, redis, _gradeCalc, new NoOpCacheService(), NullLogger<AttendanceScoreReviewService>.Instance);

        var headPrincipal = BuildPrincipal(50, UserRole.Teacher, "head1");
        var memberPrincipal = BuildPrincipal(51, UserRole.Teacher, "member1");
        var probPrincipal = BuildPrincipal(53, UserRole.ProbationaryTeacher, "prob1");
        var adminPrincipal = BuildPrincipal(52, UserRole.Admin, "admin1");

        // 1. Phân quyền Chủ nhiệm (HEAD) vs MEMBER / ProbationaryTeacher / IDOR chéo lớp
        Assert.True(await service.CanAccessPageAsync(headPrincipal));
        Assert.True(await service.CanAccessClassAsync(headPrincipal, 10, 1));
        Assert.False(await service.CanAccessClassAsync(headPrincipal, 11, 1)); // Chặn chéo lớp
        Assert.False(await service.CanAccessPageAsync(memberPrincipal));        // Chặn GLV phụ
        Assert.False(await service.CanAccessPageAsync(probPrincipal));          // Chặn Dự bị
        Assert.True(await service.CanAccessPageAsync(adminPrincipal));          // Admin được phép Dry-run

        // 2. Thống kê chuyên cần xuyên lớp (Patch #6): giữ nguyên buổi đi lễ Thứ 5 ở lớp cũ B!
        var statsRes = await service.GetStudentsWithStatsAsync(
            headPrincipal, 10, 1, new DateTime(2026, 9, 1), new DateTime(2027, 1, 15), null, onlyMissing: true, isDryRun: true);
        Assert.True(statsRes.Success);
        var stItem = Assert.Single(statsRes.Data!.Students);
        Assert.Equal(1, stItem.Stats.ThursdayMassPresent);
        Assert.Equal(1, stItem.Stats.SundayMassPresent);
        Assert.Equal(1, stItem.Stats.SundayClassPresent);

        // 3. Admin không được tạo cột thật vào DB (chỉ lưu Hệ số giả định Redis) và bị chặn Commit vào DB
        var adminCol = await service.EnsureAttendanceColumnAsync(adminPrincipal, new EnsureAttendanceColumnRequestDto { ClassId = 10, Semester = 1, WeightFactor = 2, IsDryRun = false });
        Assert.True(adminCol.Success);
        Assert.True(adminCol.IsAssumedWeight);
        Assert.Null(adminCol.AttendanceColumnId);

        var adminCommit = await service.CommitQueueToGradebookAsync(adminPrincipal, new CommitAttendanceScoresRequestDto { ClassId = 10, Semester = 1, FromDryRun = true }, "127.0.0.1");
        Assert.False(adminCommit.Success);
        Assert.Equal(403, adminCommit.StatusCode);

        // 4. Chủ nhiệm chạy Dry-run với hệ số giả định = 2, lưu 1 học sinh vào Redis rồi bấm Chốt & Lưu thật
        var headAssumed = await service.EnsureAttendanceColumnAsync(headPrincipal, new EnsureAttendanceColumnRequestDto { ClassId = 10, Semester = 1, WeightFactor = 2, IsDryRun = true });
        Assert.True(headAssumed.Success);
        Assert.True(headAssumed.IsAssumedWeight);

        var saveRedis = await service.SaveSingleItemToQueueAsync(headPrincipal, new SaveReviewItemToRedisRequestDto
        {
            ClassId = 10, Semester = 1, StudentId = 500, EnrollmentId = 9002,
            IsDryRun = true, SuggestedScore = 9.2m, FinalScore = 9.2m,
            AttendanceColumnWeight = 2, IsAssumedWeight = true, Breakdown = "Test breakdown"
        });
        Assert.True(saveRedis.Success);

        var commitRes = await service.CommitQueueToGradebookAsync(headPrincipal, new CommitAttendanceScoresRequestDto
        {
            ClassId = 10, Semester = 1, FromDryRun = true
        }, "127.0.0.1");

        Assert.True(commitRes.Success);
        Assert.Equal(1, commitRes.CommittedCount);

        // Kiểm chứng cột ATTENDANCE (Hệ số 2), GradeRecord (9.2), GradeAuditLog và Redis đã sạch bóng
        var createdCol = await db.GradeConfigurations.SingleAsync(g => g.ScoreType == GradeConfiguration.ScoreTypeAttendance);
        Assert.Equal(2, createdCol.WeightFactor);
        var savedRecord = await db.GradeRecords.SingleAsync(r => r.EnrollmentId == 9002 && r.GradeConfigurationId == createdCol.Id);
        Assert.Equal(9.20m, savedRecord.Score);
        var auditLog = await db.GradeAuditLogs.SingleAsync(a => a.EnrollmentId == 9002);
        Assert.Equal("STEP5_DRYRUN_COMMIT", auditLog.ActionSource);
        Assert.Empty(await redis.GetReviewQueueAsync(1, 1, 10, 50, isDryRun: true));
    }

    private sealed class DummyClassEvaluationService : IClassEvaluationService
    {
        public ClassEvaluationActionDescriptor ResolveClassEvaluationAction(string? className, string? gradeLevel) => new();
        public Task<bool> CanUserEvaluateClassAsync(ClaimsPrincipal user, int classId) => Task.FromResult(false);
        public Task<ClassEvaluationActionDescriptor> GetClassEvaluationHeaderAsync(int classId) => Task.FromResult(new ClassEvaluationActionDescriptor());
        public Task<ClassEvaluationSheetViewModel> BuildEvaluationSheetAsync(int classId) => Task.FromResult(new ClassEvaluationSheetViewModel());
        public Task<(bool Success, string Message, long? BatchId)> SubmitClassEvaluationAsync(SubmitClassEvaluationRequestDto request, ClaimsPrincipal user, string ipAddress) => Task.FromResult((false, string.Empty, (long?)null));
    }

    [Fact]
    public async Task GradesController_SaveSingleCell_RejectsDirectInlineEditOnAttendanceColumn()
    {
        await using var db = CreateInMemoryContext(nameof(GradesController_SaveSingleCell_RejectsDirectInlineEditOnAttendanceColumn));
        using var redis = CreateInMemoryRedisReviewService();

        var year = new AcademicYear { Id = 1, Name = "2026-2027", StartDate = new DateTime(2026, 9, 1), EndDate = new DateTime(2027, 5, 31), IsCurrent = true };
        var cls = new ClassRoom { Id = 10, Name = "Bao Đồng 1", GradeLevel = GradeLevel.BaoDong, AcademicYearId = 1, IsGradeLocked = false };
        var teacher = new User { Id = 50, Username = "head1", PasswordHash = "x", FirstName = "Head", Role = UserRole.Teacher, IsActive = true };
        var student = new Student { Id = 500, StudentCode = "BD1001", ChristianName = "Giuse", FirstName = "Nguyễn Văn", LastName = "An", DateOfBirth = new DateTime(2012, 1, 1), IsActive = true };
        var enrollment = new Enrollment { Id = 9002, StudentId = 500, ClassRoomId = 10, AcademicYearId = 1 };
        var attCol = new GradeConfiguration
        {
            Id = 77, AcademicYearId = 1, GradeLevel = GradeLevel.BaoDong, ClassRoomId = 10,
            Semester = 1, ScoreType = GradeConfiguration.ScoreTypeAttendance, DisplayName = "Chuyên cần", WeightFactor = 1, IsRequired = true
        };

        db.AcademicYears.Add(year);
        db.Classes.Add(cls);
        db.Users.Add(teacher);
        db.ClassTeachers.Add(new ClassTeacher { Id = 1, ClassRoomId = 10, AcademicYearId = 1, UserId = 50, TeacherName = "Head", RoleInClass = "HEAD" });
        db.Students.Add(student);
        db.Enrollments.Add(enrollment);
        db.GradeConfigurations.Add(attCol);
        await db.SaveChangesAsync();

        var reviewSvc = new AttendanceScoreReviewService(db, redis, _gradeCalc, new NoOpCacheService(), NullLogger<AttendanceScoreReviewService>.Instance);
        var controller = new GradesController(
            db, _gradeCalc, NullLogger<GradesController>.Instance, new NoOpCacheService(), new DummyClassEvaluationService(), reviewSvc)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = BuildPrincipal(50, UserRole.Teacher, "head1") }
            }
        };

        var result = await controller.SaveSingleCell(new SaveGradeItemDto
        {
            EnrollmentId = 9002,
            GradeConfigurationId = 77,
            Score = 9.5m
        });

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(await db.GradeRecords.ToListAsync());
    }

    [Fact]
    public void HybridFormulaEngine_SundayMassLinedUp_IsEvaluatedSeparatelyFromPresent()
    {
        var formula = new AttendanceHybridFormulaDto
        {
            BaseScore = 8.0m,
            RoundingDecimals = 1,
            Criteria = new List<AttendanceFormulaCriterionDto>
            {
                new()
                {
                    Id = "sunday_mass",
                    Label = "Đi lễ Chúa Nhật",
                    Enabled = true,
                    PerSessionRules = new List<AttendancePerSessionRuleDto>
                    {
                        new() { Enabled = true, TargetStatus = "LINED_UP", Operation = "ADD", PointsPerSession = 0.2m },
                        new() { Enabled = true, TargetStatus = "PRESENT", Operation = "ADD", PointsPerSession = 0.1m }
                    },
                    ConditionalRules = new AttendanceConditionalRuleGroupDto
                    {
                        Enabled = true,
                        TargetStatus = "LINED_UP",
                        MatchMode = AttendanceFormulaMatchModes.BestSingleMatch,
                        Conditions = new List<AttendanceConditionItemDto>
                        {
                            new() { Operator = "GREATER_THAN", Value = 4, Operation = "ADD", Points = 0.5m }
                        }
                    }
                }
            }
        };

        // 5 buổi Xếp hàng -> +1.0 (theo buổi) + 0.5 (điều kiện > 4) = +1.5; 2 buổi Có mặt -> +0.2 => 8.0 + 1.7 = 9.7
        var counters = new StudentAttendanceCountersDto
        {
            SundayMassLinedUp = 5,
            SundayMassPresent = 2
        };

        var calc = AttendanceHybridFormulaEngine.Calculate(counters, formula);
        Assert.Equal(9.7m, calc.SuggestedScore);
    }

    [Fact]
    public async Task GradesController_Index_ComputesSundayAttendanceRateAndSemesterScoresAccurately()
    {
        await using var db = CreateInMemoryContext(nameof(GradesController_Index_ComputesSundayAttendanceRateAndSemesterScoresAccurately));
        using var redis = CreateInMemoryRedisReviewService();

        var year = new AcademicYear { Id = 1, Name = "2026-2027", StartDate = new DateTime(2026, 9, 1), EndDate = new DateTime(2027, 5, 31), IsCurrent = true };
        var classMain = new ClassRoom { Id = 10, Name = "Bao Đồng 1", GradeLevel = GradeLevel.BaoDong, AcademicYearId = 1, IsGradeLocked = false };
        var classNoSunday = new ClassRoom { Id = 11, Name = "Bao Đồng 2", GradeLevel = GradeLevel.BaoDong, AcademicYearId = 1, IsGradeLocked = false };
        var classEmpty = new ClassRoom { Id = 12, Name = "Bao Đồng 3", GradeLevel = GradeLevel.BaoDong, AcademicYearId = 1, IsGradeLocked = false };
        var teacher = new User { Id = 50, Username = "head1", PasswordHash = "x", FirstName = "Head", Role = UserRole.Teacher, IsActive = true };

        var student1 = new Student { Id = 1, StudentCode = "BD1001", ChristianName = "Giuse", FirstName = "Nguyễn Văn", LastName = "An", DateOfBirth = new DateTime(2012, 1, 1), IsActive = true };
        var student2 = new Student { Id = 2, StudentCode = "BD1002", ChristianName = "Maria", FirstName = "Trần Thị", LastName = "Bình", DateOfBirth = new DateTime(2012, 2, 2), IsActive = true };
        var studentInactive = new Student { Id = 3, StudentCode = "BD1003", ChristianName = "Phêrô", FirstName = "Lê Văn", LastName = "Cường", DateOfBirth = new DateTime(2012, 3, 3), IsActive = false };
        var studentNoSunday = new Student { Id = 4, StudentCode = "BD2001", ChristianName = "Têrêsa", FirstName = "Phạm Thị", LastName = "Dung", DateOfBirth = new DateTime(2012, 4, 4), IsActive = true };

        var enr1 = new Enrollment { Id = 101, StudentId = 1, ClassRoomId = 10, AcademicYearId = 1 };
        var enr2 = new Enrollment { Id = 102, StudentId = 2, ClassRoomId = 10, AcademicYearId = 1 };
        var enrInactive = new Enrollment { Id = 103, StudentId = 3, ClassRoomId = 10, AcademicYearId = 1 };
        var enrNoSunday = new Enrollment { Id = 201, StudentId = 4, ClassRoomId = 11, AcademicYearId = 1 };

        var colHk1_15 = new GradeConfiguration { Id = 1, AcademicYearId = 1, GradeLevel = GradeLevel.BaoDong, ClassRoomId = 10, Semester = 1, ColumnIndex = 1, ScoreType = "15_MIN", DisplayName = "15p", WeightFactor = 1 };
        var colHk1_Exam = new GradeConfiguration { Id = 2, AcademicYearId = 1, GradeLevel = GradeLevel.BaoDong, ClassRoomId = 10, Semester = 1, ColumnIndex = 2, ScoreType = "SEMESTER_EXAM", DisplayName = "Thi", WeightFactor = 3 };
        var colHk1_Att = new GradeConfiguration { Id = 3, AcademicYearId = 1, GradeLevel = GradeLevel.BaoDong, ClassRoomId = 10, Semester = 1, ColumnIndex = 3, ScoreType = GradeConfiguration.ScoreTypeAttendance, DisplayName = "Chuyên cần", WeightFactor = 1 };
        var colHk2_Att = new GradeConfiguration { Id = 4, AcademicYearId = 1, GradeLevel = GradeLevel.BaoDong, ClassRoomId = 10, Semester = 2, ColumnIndex = 1, ScoreType = GradeConfiguration.ScoreTypeAttendance, DisplayName = "Chuyên cần", WeightFactor = 1 };
        var colOtherClass = new GradeConfiguration { Id = 99, AcademicYearId = 1, GradeLevel = GradeLevel.BaoDong, ClassRoomId = 99, Semester = 1, ColumnIndex = 1, ScoreType = "15_MIN", DisplayName = "Lớp khác", WeightFactor = 1 };

        db.AcademicYears.Add(year);
        db.Classes.AddRange(classMain, classNoSunday, classEmpty);
        db.Users.Add(teacher);
        db.ClassTeachers.AddRange(
            new ClassTeacher { Id = 1, ClassRoomId = 10, AcademicYearId = 1, UserId = 50, TeacherName = "Head", RoleInClass = "HEAD" },
            new ClassTeacher { Id = 2, ClassRoomId = 11, AcademicYearId = 1, UserId = 50, TeacherName = "Head", RoleInClass = "HEAD" },
            new ClassTeacher { Id = 3, ClassRoomId = 12, AcademicYearId = 1, UserId = 50, TeacherName = "Head", RoleInClass = "HEAD" }
        );
        db.Students.AddRange(student1, student2, studentInactive, studentNoSunday);
        db.Enrollments.AddRange(enr1, enr2, enrInactive, enrNoSunday);
        db.GradeConfigurations.AddRange(colHk1_15, colHk1_Exam, colHk1_Att, colHk2_Att, colOtherClass);

        db.GradeRecords.AddRange(
            // BD1001: HK1 = (8*1 + 9*3 + 10*1)/5 = 9.00, HK2 = 6.00, Year = (9*1 + 6*2)/3 = 7.00
            new GradeRecord { Id = 1, EnrollmentId = 101, GradeConfigurationId = 1, Score = 8.0m },
            new GradeRecord { Id = 2, EnrollmentId = 101, GradeConfigurationId = 2, Score = 9.0m },
            new GradeRecord { Id = 3, EnrollmentId = 101, GradeConfigurationId = 3, Score = 10.0m },
            new GradeRecord { Id = 4, EnrollmentId = 101, GradeConfigurationId = 4, Score = 6.0m },
            // Bản ghi lớp khác không được lọt vào Scores
            new GradeRecord { Id = 5, EnrollmentId = 101, GradeConfigurationId = 99, Score = 5.0m },
            // BD1002: thiếu điểm Chuyên cần HK1 & HK2
            new GradeRecord { Id = 6, EnrollmentId = 102, GradeConfigurationId = 1, Score = 8.0m },
            new GradeRecord { Id = 7, EnrollmentId = 102, GradeConfigurationId = 2, Score = 9.0m },
            new GradeRecord { Id = 8, EnrollmentId = 102, GradeConfigurationId = 99, Score = 4.0m }
        );

        db.Attendances.AddRange(
            // 2 buổi Thứ 5 -> KHÔNG được tính vào totalSessions hay presentCount
            new Attendance { Id = 1, EnrollmentId = 101, AttendanceDate = new DateTime(2026, 9, 10, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Thursday, AttendedMass = true, MassStatus = AttendanceStatus.Present, ClassAttended = true, ClassStatus = AttendanceStatus.Present },
            new Attendance { Id = 2, EnrollmentId = 102, AttendanceDate = new DateTime(2026, 9, 17, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Thursday, AttendedMass = true, MassStatus = AttendanceStatus.Present, ClassAttended = true, ClassStatus = AttendanceStatus.Present },
            // 2 ngày Chủ Nhật: BD1001 = 2/2 (100.0%), BD1002 = 1/2 (50.0%)
            new Attendance { Id = 3, EnrollmentId = 101, AttendanceDate = new DateTime(2026, 9, 13, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Sunday, ClassAttended = true, ClassStatus = AttendanceStatus.Present },
            new Attendance { Id = 4, EnrollmentId = 101, AttendanceDate = new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Sunday, ClassAttended = true, ClassStatus = AttendanceStatus.LinedUp },
            new Attendance { Id = 5, EnrollmentId = 102, AttendanceDate = new DateTime(2026, 9, 13, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Sunday, ClassAttended = true, ClassStatus = AttendanceStatus.Late },
            new Attendance { Id = 6, EnrollmentId = 102, AttendanceDate = new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Sunday, AttendedMass = true, MassStatus = AttendanceStatus.Present, ClassAttended = false, ClassStatus = AttendanceStatus.AbsentUnpermitted },
            // Lớp 11 chỉ có buổi Thứ 5 (0 buổi Chủ Nhật)
            new Attendance { Id = 7, EnrollmentId = 201, AttendanceDate = new DateTime(2026, 9, 10, 0, 0, 0, DateTimeKind.Utc), DayOfWeek = DayOfWeek.Thursday, AttendedMass = true, MassStatus = AttendanceStatus.Present, ClassAttended = true, ClassStatus = AttendanceStatus.Present }
        );
        await db.SaveChangesAsync();

        var reviewSvc = new AttendanceScoreReviewService(db, redis, _gradeCalc, new NoOpCacheService(), NullLogger<AttendanceScoreReviewService>.Instance);
        var controller = new GradesController(
            db, _gradeCalc, NullLogger<GradesController>.Instance, new NoOpCacheService(), new DummyClassEvaluationService(), reviewSvc)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = BuildPrincipal(50, UserRole.Teacher, "head1") }
            }
        };

        // 1. Lớp chính (HK1)
        var mainRes = await controller.Index(classId: 10, semester: 1);
        var mainView = Assert.IsType<ViewResult>(mainRes);
        var mainVm = Assert.IsType<ClassGradeMatrixViewModel>(mainView.Model);

        Assert.Equal(2, mainVm.Rows.Count);
        Assert.Equal("BD1001", mainVm.Rows[0].StudentCode);
        Assert.Equal("BD1002", mainVm.Rows[1].StudentCode);

        var row1 = mainVm.Rows[0];
        Assert.Equal(100.0, row1.AttendanceRate);
        Assert.Equal(9.00m, row1.Semester1Average);
        Assert.Equal(6.00m, row1.Semester2Average);
        Assert.Equal(7.00m, row1.YearAverage);
        Assert.Equal(9.00m, row1.SemesterAverage);
        Assert.False(row1.IsMissingAttendanceScore);
        Assert.Equal(3, row1.Scores.Count);
        Assert.False(row1.Scores.ContainsKey(99));
        Assert.False(row1.Scores.ContainsKey(4));
        Assert.Equal(8.0m, row1.Scores[1]);
        Assert.Equal(9.0m, row1.Scores[2]);
        Assert.Equal(10.0m, row1.Scores[3]);

        var row2 = mainVm.Rows[1];
        Assert.Equal(50.0, row2.AttendanceRate);
        Assert.Null(row2.Semester1Average);
        Assert.Null(row2.Semester2Average);
        Assert.Null(row2.YearAverage);
        Assert.True(row2.IsMissingAttendanceScore);
        Assert.Equal(2, row2.Scores.Count);
        Assert.False(row2.Scores.ContainsKey(99));

        // 2. Lớp có 0 buổi Chủ Nhật -> AttendanceRate mặc định 100.0
        var noSundayRes = await controller.Index(classId: 11, semester: 1);
        var noSundayView = Assert.IsType<ViewResult>(noSundayRes);
        var noSundayVm = Assert.IsType<ClassGradeMatrixViewModel>(noSundayView.Model);
        var singleRow = Assert.Single(noSundayVm.Rows);
        Assert.Equal(100.0, singleRow.AttendanceRate);

        // 3. Lớp rỗng (0 enrollment active) -> Rows rỗng không lỗi
        var emptyRes = await controller.Index(classId: 12, semester: 1);
        var emptyView = Assert.IsType<ViewResult>(emptyRes);
        var emptyVm = Assert.IsType<ClassGradeMatrixViewModel>(emptyView.Model);
        Assert.Empty(emptyVm.Rows);
    }
}
