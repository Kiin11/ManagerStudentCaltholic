using System.Security.Claims;
using System.Text;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ManagerStudentCaltholic.Tests;

public class AttendanceFormulaSampleTests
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

    private sealed class FakeGoogleDriveStorageService : IGoogleDriveStorageService
    {
        private readonly ParishDbContext _db;
        public string? LastCategory { get; private set; }
        public int UploadCalls { get; private set; }

        public FakeGoogleDriveStorageService(ParishDbContext db) => _db = db;

        public async Task<CloudMediaFile> UploadAsync(CloudUploadRequest request, CancellationToken ct = default)
        {
            UploadCalls++;
            LastCategory = request.Category;
            var file = new CloudMediaFile
            {
                Category = request.Category,
                EntityName = request.EntityName,
                EntityId = request.EntityId,
                OriginalFileName = request.OriginalFileName,
                StoredFileName = $"stored_{request.OriginalFileName}",
                ContentType = request.ContentType,
                FileSize = request.Content.CanSeek ? request.Content.Length : 10,
                StorageProvider = CloudStorageProvider.GoogleDrive,
                ExternalFileId = $"drive-{Guid.NewGuid():N}",
                SyncStatus = CloudSyncStatus.Success,
                UploadedBy = request.UploadedBy,
                UploadedByUserId = request.UploadedByUserId,
                CreatedAt = DateTime.UtcNow
            };
            _db.CloudMediaFiles.Add(file);
            await _db.SaveChangesAsync(ct);
            return file;
        }

        public Task<CloudDownloadResult?> DownloadAsync(long cloudMediaFileId, CancellationToken ct = default) => Task.FromResult<CloudDownloadResult?>(null);
        public Task<bool> DeleteAsync(long cloudMediaFileId, bool deletePhysicalOnDrive = true, CancellationToken ct = default) => Task.FromResult(false);
        public Task<string?> EnsureFolderPathAsync(IEnumerable<string> folderSegments, string? rootFolderIdOverride = null, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<bool> RetrySyncFallbackFileAsync(long cloudMediaFileId, CancellationToken ct = default) => Task.FromResult(false);
        public Task<int> RetryAllPendingFallbackFilesAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task<DriveFileCheckStatus> CheckFileExistsOnDriveAsync(string? externalFileId, CancellationToken ct = default) => Task.FromResult(DriveFileCheckStatus.Exists);
        public Task<bool> EnsureLocalFileSyncedToDriveAsync(long cloudMediaFileId, string localFilePath, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> DeleteFileOnDriveOnlyAsync(string externalFileId, CancellationToken ct = default) => Task.FromResult(false);
        public Task<CloudStorageHealthDto> GetHealthStatusAsync(CancellationToken ct = default) => Task.FromResult(new CloudStorageHealthDto());
        public Task<List<CloudMediaSummaryDto>> GetMediaForEntityAsync(string entityName, long entityId, string? category = null, CancellationToken ct = default) => Task.FromResult(new List<CloudMediaSummaryDto>());
        public Task<Dictionary<long, List<CloudMediaSummaryDto>>> GetMediaMapForEntitiesAsync(string entityName, IEnumerable<long> entityIds, string? category = null, CancellationToken ct = default) => Task.FromResult(new Dictionary<long, List<CloudMediaSummaryDto>>());
    }

    private static IFormFile BuildFormFile(string fileName, string contentType, byte[] bytes)
    {
        var ms = new MemoryStream(bytes);
        return new FormFile(ms, 0, bytes.Length, "ReferencePdfFile", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };
    }

    [Theory]
    [InlineData(0, 10.00)]
    [InlineData(1, 10.00)]
    [InlineData(2, 10.00)]
    [InlineData(3, 9.25)]
    [InlineData(4, 8.50)]
    [InlineData(5, 7.75)]
    [InlineData(6, 7.00)]
    [InlineData(7, 6.00)]
    [InlineData(8, 5.00)]
    [InlineData(9, 4.00)]
    public void ParishStandard_ClassExcusedTiers_MatchPdf2026(int excusedAbsent, decimal expectedClassScore)
    {
        var formula = AttendanceHybridFormulaDto.CreateParishStandard(weight: 2, includeSundayMass: false);
        var res = AttendanceHybridFormulaEngine.Calculate(new StudentAttendanceCountersDto
        {
            SundayClassAbsentExcused = excusedAbsent
        }, formula);

        Assert.Equal(expectedClassScore, res.ClassAttendanceScore);
        Assert.Equal(expectedClassScore, res.SuggestedScore);
        if (excusedAbsent >= 9)
        {
            Assert.NotEmpty(res.DisciplineAlerts);
        }
        else
        {
            Assert.Empty(res.DisciplineAlerts);
        }
    }

    [Theory]
    [InlineData(1, false, 8.00, 0)]
    [InlineData(1, true, 9.00, 0)]
    [InlineData(2, false, 6.00, 1)]
    [InlineData(2, true, 7.00, 1)]
    [InlineData(3, false, 4.00, 1)]
    [InlineData(3, true, 5.00, 1)]
    public void ParishStandard_ClassUnexcusedTiers_SupportStandardAndRemindedOnTime(
        int unexcusedAbsent, bool remindedOnTime, decimal expectedScore, int expectedAlertCount)
    {
        var formula = AttendanceHybridFormulaDto.CreateParishStandard(weight: 2, includeSundayMass: false);
        var res = AttendanceHybridFormulaEngine.Calculate(new StudentAttendanceCountersDto
        {
            SundayClassAbsentUnexcused = unexcusedAbsent,
            SundayClassUnexcusedRemindedOnTime = remindedOnTime
        }, formula);

        Assert.Equal(expectedScore, res.ClassAttendanceScore);
        Assert.Equal(expectedScore, res.SuggestedScore);
        Assert.Equal(expectedAlertCount, res.DisciplineAlerts.Count);
    }

    [Theory]
    [InlineData(4, 6, 7, 5.00)]   // PDF ví dụ 1: 4 XH + 6 ĐL (không XH) = 7 buổi => 5 điểm
    [InlineData(0, 12, 6, 4.00)]  // PDF ví dụ 2: 0 XH + 12 ĐL = 6 buổi => 4 điểm
    [InlineData(2, 4, 4, 2.00)]   // PDF ví dụ 3: 2 XH + 4 ĐL = 4 buổi => 2 điểm
    [InlineData(12, 0, 12, 10.00)]
    [InlineData(14, 0, 14, 10.00)]
    [InlineData(11, 0, 11, 9.00)]
    [InlineData(10, 0, 10, 8.00)]
    [InlineData(9, 0, 9, 7.00)]
    [InlineData(8, 0, 8, 6.00)]
    [InlineData(5, 0, 5, 3.00)]
    [InlineData(3, 0, 3, 1.00)]
    [InlineData(1, 0, 1, 1.00)]
    [InlineData(0, 1, 0, 1.00)]   // Có đi lễ 1 buổi chưa xếp hàng -> 1 điểm (không phải 0)
    [InlineData(0, 0, 0, 0.00)]   // Không đi lễ buổi nào -> 0 điểm
    public void ParishStandard_SundayMassConversion_MatchesPdfPage2Examples(
        int linedUp, int nonLinedUp, int expectedEffective, decimal expectedMassScore)
    {
        var formula = AttendanceHybridFormulaDto.CreateParishStandard(weight: 2, includeSundayMass: true);
        var res = AttendanceHybridFormulaEngine.Calculate(new StudentAttendanceCountersDto
        {
            SundayMassLinedUp = linedUp,
            SundayMassPresent = nonLinedUp
        }, formula);

        Assert.Equal(expectedEffective, res.EffectiveSundayMassSessions);
        Assert.Equal(expectedMassScore, res.SundayMassAttendanceScore);
        // Đi học 10.0 + Đi lễ expectedMassScore -> TB = (10 + expectedMassScore) / 2
        Assert.Equal(Math.Round((10.00m + expectedMassScore) / 2m, 2, MidpointRounding.AwayFromZero), res.SuggestedScore);
    }

    [Fact]
    public void ParishStandard_ThursdayBonus_AddsToAttendanceAverageAndCapsAt10AndGiftAt11()
    {
        var formula = AttendanceHybridFormulaDto.CreateParishStandard(weight: 2, includeSundayMass: true);

        // CC Đi học = 8.50 (4 CP), CC Lễ CN = 6.00 (8 XH) => TB = 7.25
        // Lễ T5 = 5 buổi => +1.25 => Chuyên cần = 7.25 + 1.25 = 8.50
        var normal = AttendanceHybridFormulaEngine.Calculate(new StudentAttendanceCountersDto
        {
            SundayClassAbsentExcused = 4,
            SundayMassLinedUp = 8,
            ThursdayMassPresent = 5
        }, formula);

        Assert.Equal(8.50m, normal.ClassAttendanceScore);
        Assert.Equal(6.00m, normal.SundayMassAttendanceScore);
        Assert.Equal(7.25m, normal.AttendanceAverageBeforeBonus);
        Assert.Equal(1.25m, normal.ThursdayBonusScore);
        Assert.Equal(8.50m, normal.SuggestedScore);
        Assert.False(normal.EligibleForThursdayGift);
        Assert.False(normal.WasClampedToMax);

        // Lễ T5 = 12 buổi => bonus trần 2.50 (không phải 3.00), đạt quà lưu niệm >= 11
        // CC Đi học 10.0 + CC Lễ CN 10.0 => TB 10.0 + 2.50 => trần 10.0
        var capped = AttendanceHybridFormulaEngine.Calculate(new StudentAttendanceCountersDto
        {
            SundayMassLinedUp = 12,
            ThursdayMassPresent = 12
        }, formula);

        Assert.Equal(2.50m, capped.ThursdayBonusScore);
        Assert.True(capped.EligibleForThursdayGift);
        Assert.Equal(10.00m, capped.SuggestedScore);
        Assert.True(capped.WasClampedToMax);
        Assert.Contains("không cộng dồn", capped.Breakdown);
    }

    [Theory]
    [InlineData("Tiền Khai Tâm", "Khai Tâm", true)]
    [InlineData("Khai Tâm 1A", "Khai Tâm", true)]
    [InlineData("Khai Tâm 1B", "Khai Tâm", true)]
    [InlineData("KT 1A", "Khai Tâm", true)]
    [InlineData("Khai Tâm 2A", "Khai Tâm", false)]
    [InlineData("Rước Lễ 1", "Rước Lễ", false)]
    [InlineData("Bao Đồng 3", "Bao Đồng", false)]
    public void IsSundayMassExemptClass_DetectsExactPdfExemptClasses(string className, string gradeLevel, bool expectedExempt)
    {
        Assert.Equal(expectedExempt, AttendanceHybridFormulaEngine.IsSundayMassExemptClass(className, gradeLevel));
    }

    [Fact]
    public async Task FormulaConfigService_TwoTierInheritance_Isolation_Reset_PdfUpload_AndRbac()
    {
        await using var db = CreateInMemoryContext(nameof(FormulaConfigService_TwoTierInheritance_Isolation_Reset_PdfUpload_AndRbac));
        var fakeStorage = new FakeGoogleDriveStorageService(db);
        var svc = new AttendanceFormulaConfigService(db, fakeStorage, NullLogger<AttendanceFormulaConfigService>.Instance);

        var year = new AcademicYear { Id = 1, Name = "2026-2027", StartDate = new DateTime(2026, 9, 1), EndDate = new DateTime(2027, 5, 31), IsCurrent = true };
        var classA = new ClassRoom { Id = 10, Name = "Rước Lễ 1A", GradeLevel = GradeLevel.RuocLe, AcademicYearId = 1 };
        var classB = new ClassRoom { Id = 11, Name = "Rước Lễ 1B", GradeLevel = GradeLevel.RuocLe, AcademicYearId = 1 };
        var classExempt = new ClassRoom { Id = 12, Name = "Khai Tâm 1A", GradeLevel = GradeLevel.KhaiTam, AcademicYearId = 1 };

        db.AcademicYears.Add(year);
        db.Classes.AddRange(classA, classB, classExempt);
        db.ClassTeachers.AddRange(
            new ClassTeacher { Id = 1, ClassRoomId = 10, AcademicYearId = 1, UserId = 100, TeacherName = "HeadA", RoleInClass = "HEAD" },
            new ClassTeacher { Id = 2, ClassRoomId = 10, AcademicYearId = 1, UserId = 101, TeacherName = "MemberA", RoleInClass = "MEMBER" }
        );
        await db.SaveChangesAsync();

        var admin = BuildPrincipal(1, UserRole.Admin, "admin");
        var board = BuildPrincipal(2, UserRole.ExecutiveBoard, "board");
        var headA = BuildPrincipal(100, UserRole.Teacher, "headA");
        var memberA = BuildPrincipal(101, UserRole.Teacher, "memberA");
        var prob = BuildPrincipal(102, UserRole.ProbationaryTeacher, "prob");

        // 1. Chặn non-Admin/Board lưu PARISH_SAMPLE
        var samplePreset = AttendanceHybridFormulaDto.CreateParishStandard(2, true);
        var deniedSample = await svc.SaveParishSampleAsync(headA, 1, 1, samplePreset, null);
        Assert.False(deniedSample.Success);
        Assert.Equal(403, deniedSample.StatusCode);

        // 2. Chặn file không phải PDF / sai magic bytes
        var badFile = BuildFormFile("quy_dinh.pdf", "application/pdf", Encoding.UTF8.GetBytes("NOT_A_PDF"));
        var badPdfRes = await svc.SaveParishSampleAsync(admin, 1, 1, samplePreset, badFile);
        Assert.False(badPdfRes.Success);
        Assert.Equal(400, badPdfRes.StatusCode);

        // 3. ExecutiveBoard upload PDF hợp lệ & lưu PARISH_SAMPLE
        var validPdf = BuildFormFile("QuyUoc_2026.pdf", "application/pdf", Encoding.ASCII.GetBytes("%PDF-1.7\n%sample"));
        samplePreset.ParishRule!.ThursdayBonusRule.PointsPerSession = 0.30m;
        var savedSample = await svc.SaveParishSampleAsync(board, 1, 1, samplePreset, validPdf);
        Assert.True(savedSample.Success);
        Assert.Equal(1, fakeStorage.UploadCalls);
        Assert.Equal(CloudMediaCategory.AttendanceRulePdf, fakeStorage.LastCategory);
        Assert.NotNull(savedSample.Data?.ReferencePdfFileId);
        Assert.StartsWith("/media/", savedSample.Data!.ReferencePdfUrl);

        // 4. Lớp chưa custom tự động kế thừa PARISH_SAMPLE + link PDF
        var (formulaA, srcA) = await svc.GetEffectiveConfigAsync(1, 1, 10, classA.Name, classA.GradeLevel, 2, headA, false);
        Assert.Equal(AttendanceFormulaScopeType.ParishSample, srcA.ScopeType);
        Assert.False(srcA.IsClassCustom);
        Assert.Equal(0.30m, formulaA.ParishRule!.ThursdayBonusRule.PointsPerSession);
        Assert.Equal(savedSample.Data.ReferencePdfFileId, srcA.ReferencePdfFileId);
        Assert.True(formulaA.ParishRule.SundayMassRule.IncludeSundayMass);

        // 5. Lớp Khai Tâm 1A kế thừa PARISH_SAMPLE nhưng tự động miễn Đi lễ CN
        var (formulaExempt, srcExempt) = await svc.GetEffectiveConfigAsync(1, 1, 12, classExempt.Name, classExempt.GradeLevel, 2, admin, false);
        Assert.False(formulaExempt.ParishRule!.SundayMassRule.IncludeSundayMass);
        Assert.True(srcExempt.IsSundayMassExemptDefault);

        // 6. Chặn MEMBER, ProbationaryTeacher & IDOR chéo lớp (headA sửa classB)
        Assert.Equal(403, (await svc.SaveClassCustomAsync(memberA, 1, 1, 10, samplePreset)).StatusCode);
        Assert.Equal(403, (await svc.SaveClassCustomAsync(prob, 1, 1, 10, samplePreset)).StatusCode);
        Assert.Equal(403, (await svc.SaveClassCustomAsync(headA, 1, 1, 11, samplePreset)).StatusCode);

        // 7. headA tùy chỉnh riêng classA -> KHÔNG ảnh hưởng classB & vẫn xem được PDF mẫu
        var customA = AttendanceHybridFormulaDto.CreateParishStandard(2, true);
        customA.ParishRule!.ThursdayBonusRule.PointsPerSession = 0.50m;
        var saveCustom = await svc.SaveClassCustomAsync(headA, 1, 1, 10, customA);
        Assert.True(saveCustom.Success);
        Assert.True(saveCustom.Source!.IsClassCustom);

        var (reloadedA, srcReloadedA) = await svc.GetEffectiveConfigAsync(1, 1, 10, classA.Name, classA.GradeLevel, 2, headA, false);
        var (reloadedB, srcReloadedB) = await svc.GetEffectiveConfigAsync(1, 1, 11, classB.Name, classB.GradeLevel, 2, admin, false);
        Assert.Equal(0.50m, reloadedA.ParishRule!.ThursdayBonusRule.PointsPerSession);
        Assert.Equal(savedSample.Data.ReferencePdfFileId, srcReloadedA.ReferencePdfFileId);
        Assert.Equal(0.30m, reloadedB.ParishRule!.ThursdayBonusRule.PointsPerSession);
        Assert.False(srcReloadedB.IsClassCustom);

        // 8. headA bấm Khôi phục về mẫu chuẩn -> quay lại đúng 0.30m từ PARISH_SAMPLE
        var resetRes = await svc.ResetClassToParishSampleAsync(headA, 1, 1, 10);
        Assert.True(resetRes.Success);
        Assert.False(resetRes.Source!.IsClassCustom);
        Assert.Equal(0.30m, resetRes.Formula!.ParishRule!.ThursdayBonusRule.PointsPerSession);
    }

    [Fact]
    public async Task EndToEnd_Step4ToRedisToStep5Commit_StoresSingleAttendanceColumnWith3SubscoreBreakdown()
    {
        await using var db = CreateInMemoryContext(nameof(EndToEnd_Step4ToRedisToStep5Commit_StoresSingleAttendanceColumnWith3SubscoreBreakdown));
        using var redis = CreateInMemoryRedisReviewService();
        var formulaSvc = new AttendanceFormulaConfigService(db, new FakeGoogleDriveStorageService(db), NullLogger<AttendanceFormulaConfigService>.Instance);
        var reviewSvc = new AttendanceScoreReviewService(db, redis, _gradeCalc, new NoOpCacheService(), NullLogger<AttendanceScoreReviewService>.Instance, formulaSvc);

        var year = new AcademicYear { Id = 1, Name = "2026-2027", StartDate = new DateTime(2026, 9, 1), EndDate = new DateTime(2027, 5, 31), IsCurrent = true };
        var cls = new ClassRoom { Id = 10, Name = "Thêm Sức 1", GradeLevel = GradeLevel.ThemSuc, AcademicYearId = 1 };
        var student = new Student { Id = 500, StudentCode = "TS1001", ChristianName = "Giuse", FirstName = "Trần", LastName = "An", DateOfBirth = new DateTime(2014, 1, 1), IsActive = true };
        var enr = new Enrollment { Id = 9001, StudentId = 500, ClassRoomId = 10, AcademicYearId = 1 };

        db.AcademicYears.Add(year);
        db.Classes.Add(cls);
        db.ClassTeachers.Add(new ClassTeacher { Id = 1, ClassRoomId = 10, AcademicYearId = 1, UserId = 50, TeacherName = "Head", RoleInClass = "HEAD" });
        db.Students.Add(student);
        db.Enrollments.Add(enr);
        await db.SaveChangesAsync();

        var head = BuildPrincipal(50, UserRole.Teacher, "head");
        var preset = AttendanceHybridFormulaDto.CreateParishStandard(2, true);
        var calc = AttendanceHybridFormulaEngine.Calculate(new StudentAttendanceCountersDto
        {
            SundayClassAbsentExcused = 4, // 8.50
            SundayMassLinedUp = 8,        // 6.00
            ThursdayMassPresent = 4       // +1.00 => TB 7.25 + 1.00 = 8.25
        }, preset);

        Assert.Equal(8.25m, calc.SuggestedScore);

        var saveRedis = await reviewSvc.SaveSingleItemToQueueAsync(head, new SaveReviewItemToRedisRequestDto
        {
            ClassId = 10,
            Semester = 1,
            StudentId = 500,
            EnrollmentId = 9001,
            IsDryRun = false,
            AttendanceColumnWeight = 2,
            ClassAttendanceScore = calc.ClassAttendanceScore,
            SundayMassAttendanceScore = calc.SundayMassAttendanceScore,
            AttendanceAverageBeforeBonus = calc.AttendanceAverageBeforeBonus,
            ThursdayBonusScore = calc.ThursdayBonusScore,
            SundayMassIncluded = true,
            SuggestedScore = calc.SuggestedScore,
            FinalScore = calc.SuggestedScore,
            Breakdown = calc.Breakdown
        });
        Assert.True(saveRedis.Success);
        Assert.Equal(8.50m, saveRedis.SavedItem!.ClassAttendanceScore);
        Assert.Equal(6.00m, saveRedis.SavedItem.SundayMassAttendanceScore);
        Assert.Equal(1.00m, saveRedis.SavedItem.ThursdayBonusScore);

        var commit = await reviewSvc.CommitQueueToGradebookAsync(head, new CommitAttendanceScoresRequestDto
        {
            ClassId = 10, Semester = 1, FromDryRun = false, FormulaSnapshot = preset
        }, "127.0.0.1");

        Assert.True(commit.Success);
        Assert.Equal(1, commit.CommittedCount);

        // Chỉ duy nhất 1 cột ATTENDANCE trong GradeConfigurations
        var attCols = await db.GradeConfigurations.ToListAsync();
        Assert.Single(attCols);
        Assert.Equal(GradeConfiguration.ScoreTypeAttendance, attCols[0].ScoreType);

        var record = await db.GradeRecords.SingleAsync();
        Assert.Equal(8.25m, record.Score);
        Assert.Contains("CC Đi học: 8.50", record.Note);
        Assert.Contains("CC Lễ CN: 6.00", record.Note);
        Assert.Contains("Cộng Lễ T5: +1.00", record.Note);

        // Kiểm chứng bảng phụ StudentAttendanceScoreDetails gắn khóa theo StudentId
        var detail = await db.StudentAttendanceScoreDetails.SingleAsync();
        Assert.Equal(500, detail.StudentId);
        Assert.Equal(1, detail.AcademicYearId);
        Assert.Equal(1, detail.Semester);
        Assert.Equal(record.Id, detail.GradeRecordId);
        Assert.Equal(8.50m, detail.ClassAttendanceScore);
        Assert.Equal(6.00m, detail.SundayMassAttendanceScore);
        Assert.Equal(1.00m, detail.ThursdayBonusScore);
        Assert.Equal(8.25m, detail.FinalAttendanceScore);
        Assert.False(detail.IsManualOverride);
    }

    [Fact]
    public async Task ManualPerComponentOverride_UpsertsStudentAttendanceScoreDetails_AndReloadsInStats()
    {
        await using var db = CreateInMemoryContext(nameof(ManualPerComponentOverride_UpsertsStudentAttendanceScoreDetails_AndReloadsInStats));
        using var redis = CreateInMemoryRedisReviewService();
        var formulaSvc = new AttendanceFormulaConfigService(db, new FakeGoogleDriveStorageService(db), NullLogger<AttendanceFormulaConfigService>.Instance);
        var reviewSvc = new AttendanceScoreReviewService(db, redis, _gradeCalc, new NoOpCacheService(), NullLogger<AttendanceScoreReviewService>.Instance, formulaSvc);

        var year = new AcademicYear { Id = 1, Name = "2026-2027", StartDate = new DateTime(2026, 9, 1), EndDate = new DateTime(2027, 5, 31), IsCurrent = true };
        var cls = new ClassRoom { Id = 10, Name = "Thêm Sức 1", GradeLevel = GradeLevel.ThemSuc, AcademicYearId = 1 };
        var student = new Student { Id = 777, StudentCode = "TS1777", ChristianName = "Maria", FirstName = "Lê", LastName = "Bình", DateOfBirth = new DateTime(2014, 5, 5), IsActive = true };
        var enr = new Enrollment { Id = 9777, StudentId = 777, ClassRoomId = 10, AcademicYearId = 1 };

        db.AcademicYears.Add(year);
        db.Classes.Add(cls);
        db.ClassTeachers.Add(new ClassTeacher { Id = 1, ClassRoomId = 10, AcademicYearId = 1, UserId = 50, TeacherName = "Head", RoleInClass = "HEAD" });
        db.Students.Add(student);
        db.Enrollments.Add(enr);
        await db.SaveChangesAsync();

        var head = BuildPrincipal(50, UserRole.Teacher, "head");

        // Lần 1: Lưu tự động
        await reviewSvc.SaveSingleItemToQueueAsync(head, new SaveReviewItemToRedisRequestDto
        {
            ClassId = 10, Semester = 1, StudentId = 777, EnrollmentId = 9777, IsDryRun = false,
            AttendanceColumnWeight = 2,
            ClassAttendanceScore = 7.00m, SundayMassAttendanceScore = 5.00m,
            AttendanceAverageBeforeBonus = 6.00m, ThursdayBonusScore = 0.00m,
            SundayMassIncluded = true, SuggestedScore = 6.00m, FinalScore = 6.00m
        });
        var commit1 = await reviewSvc.CommitQueueToGradebookAsync(head, new CommitAttendanceScoresRequestDto
        {
            ClassId = 10, Semester = 1, FromDryRun = false
        }, "127.0.0.1");
        Assert.True(commit1.Success);

        // Lần 2: Sửa tay từng cột thành phần (Đi học 9.0, Đi lễ CN 8.0, Cộng Lễ T5 +1.0 -> Chuyên cần 9.5)
        await reviewSvc.SaveSingleItemToQueueAsync(head, new SaveReviewItemToRedisRequestDto
        {
            ClassId = 10, Semester = 1, StudentId = 777, EnrollmentId = 9777, IsDryRun = false,
            AttendanceColumnWeight = 2,
            ClassAttendanceScore = 9.00m, SundayMassAttendanceScore = 8.00m,
            AttendanceAverageBeforeBonus = 8.50m, ThursdayBonusScore = 1.00m,
            SundayMassIncluded = true, UnexcusedRemindedOnTime = true,
            IsManualOverride = true, ManualNote = "Bổ sung phiếu đi lễ và đơn xin phép",
            SuggestedScore = 6.00m, FinalScore = 9.50m,
            Breakdown = "[Sửa tay] CC Đi học: 9.00 | CC Lễ CN: 8.00 => TB: 8.50 | Cộng Lễ T5: +1.00 => Chuyên cần: 9.50/10"
        });
        var commit2 = await reviewSvc.CommitQueueToGradebookAsync(head, new CommitAttendanceScoresRequestDto
        {
            ClassId = 10, Semester = 1, FromDryRun = false
        }, "127.0.0.1");
        Assert.True(commit2.Success);

        // Đảm bảo chỉ có duy nhất 1 dòng trong StudentAttendanceScoreDetails (upsert theo StudentId + Year + Semester)
        var detail = await db.StudentAttendanceScoreDetails.SingleAsync();
        Assert.Equal(777, detail.StudentId);
        Assert.Equal(9.00m, detail.ClassAttendanceScore);
        Assert.Equal(8.00m, detail.SundayMassAttendanceScore);
        Assert.Equal(8.50m, detail.AttendanceAverageBeforeBonus);
        Assert.Equal(1.00m, detail.ThursdayBonusScore);
        Assert.Equal(9.50m, detail.FinalAttendanceScore);
        Assert.True(detail.IsManualOverride);
        Assert.True(detail.UnexcusedRemindedOnTime);
        Assert.Equal("Bổ sung phiếu đi lễ và đơn xin phép", detail.ManualNote);

        // GetStudentsWithStatsAsync phải trả về lại đúng điểm thành phần đã lưu
        var statsRes = await reviewSvc.GetStudentsWithStatsAsync(
            head, 10, 1, new DateTime(2026, 9, 1), new DateTime(2027, 1, 15), null, onlyMissing: false, isDryRun: false);
        Assert.True(statsRes.Success);
        var st = Assert.Single(statsRes.Data!.Students);
        Assert.Equal(9.00m, st.ExistingDbClassScore);
        Assert.Equal(8.00m, st.ExistingDbSundayMassScore);
        Assert.Equal(1.00m, st.ExistingDbThursdayBonusScore);
        Assert.True(st.ExistingDbIsManualOverride);
        Assert.Equal("Bổ sung phiếu đi lễ và đơn xin phép", st.ExistingDbManualNote);
        Assert.True(st.ExistingDbUnexcusedRemindedOnTime);
    }
}
