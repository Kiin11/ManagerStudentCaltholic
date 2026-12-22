using System.Security.Claims;
using ManagerStudentCaltholic.Controllers;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.Entities;
using ManagerStudentCaltholic.Models.ViewModels;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ManagerStudentCaltholic.Tests;

public class FeatureNavigationCleanupTests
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

    private static AcademicYear CreateStandardYear() => new()
    {
        Id = 1,
        Name = "2026-2027",
        StartDate = new DateTime(2026, 9, 1),
        EndDate = new DateTime(2027, 6, 30),
        IsCurrent = true
    };

    [Fact]
    public async Task EnsureDefaultRulesSeeded_RemovesDuplicateAttendanceDirect_UpdatesGuestAndSeasonalDefaults()
    {
        await using var db = CreateInMemoryContext(nameof(EnsureDefaultRulesSeeded_RemovesDuplicateAttendanceDirect_UpdatesGuestAndSeasonalDefaults));

        // Seed legacy database state before cleanup
        db.FeaturePermissionRules.AddRange(
            new FeaturePermissionRule { FeatureCode = "COM_LOOKUP", MasterCode = "COMMON", DisplayName = "Lookup", AllowedRolesCsv = "ALL", SortOrder = 1, IsEnabled = true },
            new FeaturePermissionRule { FeatureCode = "COM_REGISTRATION", MasterCode = "COMMON", DisplayName = "Reg", AllowedRolesCsv = "ALL", SortOrder = 2, IsEnabled = true },
            new FeaturePermissionRule { FeatureCode = "COM_REG_STATUS", MasterCode = "COMMON", DisplayName = "Reg Status", AllowedRolesCsv = "ALL", SortOrder = 3, IsEnabled = true },
            new FeaturePermissionRule { FeatureCode = "ACD_ATTENDANCE_DIRECT", MasterCode = "ACADEMIC", DisplayName = "Điểm Danh Lớp", TargetUrl = "/Attendance/Index?classId={class_id}", AllowedRolesCsv = "Admin,Teacher", SortOrder = 3, IsEnabled = true },
            new FeaturePermissionRule { FeatureCode = "ACD_STUDENTS", MasterCode = "ACADEMIC", DisplayName = "Students", AllowedRolesCsv = "Admin,Teacher", SortOrder = 4, IsEnabled = true },
            new FeaturePermissionRule { FeatureCode = "SAC_ADMISSIONS", MasterCode = "SACRAMENT", DisplayName = "Admissions", AllowedRolesCsv = "Admin,ExecutiveBoard", SortOrder = 4, IsEnabled = true },
            new FeaturePermissionRule { FeatureCode = "SAC_PROMOTION", MasterCode = "SACRAMENT", DisplayName = "Promotion", AllowedRolesCsv = "Admin,ExecutiveBoard", SortOrder = 3, IsEnabled = true },
            new FeaturePermissionRule { FeatureCode = "GOV_ROTATION", MasterCode = "GOVERNANCE", DisplayName = "Rotation", AllowedRolesCsv = "Admin,ExecutiveBoard", SortOrder = 3, IsEnabled = true }
        );
        await db.SaveChangesAsync();

        var service = new FeatureNavigationService(db, NullLogger<FeatureNavigationService>.Instance, () => new DateTime(2026, 12, 22));
        await service.EnsureDefaultRulesSeededAsync();

        var rules = await db.FeaturePermissionRules.AsNoTracking().ToDictionaryAsync(r => r.FeatureCode);

        Assert.False(rules.ContainsKey("ACD_ATTENDANCE_DIRECT"));

        Assert.Equal(FeatureSeasonMode.GuestRoleToken, rules["COM_LOOKUP"].AllowedRolesCsv);
        Assert.Equal(FeatureSeasonMode.GuestRoleToken, rules["COM_REGISTRATION"].AllowedRolesCsv);
        Assert.Equal(FeatureSeasonMode.GuestRoleToken, rules["COM_REG_STATUS"].AllowedRolesCsv);

        Assert.Equal(FeatureSeasonMode.Always, rules["COM_LOOKUP"].SeasonMode);
        Assert.Equal(FeatureSeasonMode.StartOfYear, rules["COM_REGISTRATION"].SeasonMode);
        Assert.Equal(FeatureSeasonMode.StartOfYear, rules["COM_REG_STATUS"].SeasonMode);
        Assert.Equal(FeatureSeasonMode.StartOfYear, rules["SAC_ADMISSIONS"].SeasonMode);
        Assert.Equal(FeatureSeasonMode.EndOfYear, rules["SAC_PROMOTION"].SeasonMode);
        Assert.Equal(FeatureSeasonMode.EndOfYear, rules["GOV_ROTATION"].SeasonMode);

        Assert.Equal(1, rules["ACD_STUDENTS"].SortOrder);
        Assert.Equal(2, rules["ACD_CLASSES"].SortOrder);
        Assert.Equal(3, rules["ACD_LESSON_PLANS"].SortOrder);
        Assert.Equal(4, rules["ACD_FACILITIES"].SortOrder);
        Assert.Equal(5, rules["ACD_GRADEBOOK"].SortOrder);
        Assert.Equal(6, rules["ACD_ATTENDANCE_SCORE_REVIEW"].SortOrder);
        Assert.Equal(7, rules["ACD_PRINT_REPORTS"].SortOrder);

        Assert.Contains("Hangfire", rules["GOV_SYSTEM_LOGS"].Description);
    }

    [Fact]
    public async Task CommonWorkspace_PublicParentCards_VisibleForGuestAndParent_HiddenForStaffAndAdmin()
    {
        await using var db = CreateInMemoryContext(nameof(CommonWorkspace_PublicParentCards_VisibleForGuestAndParent_HiddenForStaffAndAdmin));
        db.AcademicYears.Add(CreateStandardYear());
        await db.SaveChangesAsync();

        // Start-of-year date so registration cards are in season for Guest/Parent checks
        var service = new FeatureNavigationService(db, NullLogger<FeatureNavigationService>.Instance, () => new DateTime(2026, 8, 15));

        var guestVm = await service.GetAuthorizedWorkspaceAsync(new ClaimsPrincipal(new ClaimsIdentity()), "COMMON");
        var guestCommon = guestVm.Masters.Single(m => m.MasterCode == "COMMON").Features.Select(f => f.FeatureCode).ToHashSet();
        Assert.Contains("COM_LOOKUP", guestCommon);
        Assert.Contains("COM_REGISTRATION", guestCommon);
        Assert.Contains("COM_REG_STATUS", guestCommon);

        var parentVm = await service.GetAuthorizedWorkspaceAsync(BuildPrincipal(10, UserRole.Parent, "parent"), "COMMON");
        var parentCommon = parentVm.Masters.Single(m => m.MasterCode == "COMMON").Features.Select(f => f.FeatureCode).ToHashSet();
        Assert.Contains("COM_LOOKUP", parentCommon);
        Assert.Contains("COM_REGISTRATION", parentCommon);
        Assert.Contains("COM_REG_STATUS", parentCommon);

        foreach (var staffRole in new[] { UserRole.Teacher, UserRole.ExecutiveBoard, UserRole.Admin })
        {
            var vm = await service.GetAuthorizedWorkspaceAsync(BuildPrincipal(20, staffRole, staffRole), "COMMON");
            var commonCodes = vm.Masters.Single(m => m.MasterCode == "COMMON").Features.Select(f => f.FeatureCode).ToHashSet();
            Assert.DoesNotContain("COM_LOOKUP", commonCodes);
            Assert.DoesNotContain("COM_REGISTRATION", commonCodes);
            Assert.DoesNotContain("COM_REG_STATUS", commonCodes);
            Assert.Contains("COM_ANNOUNCEMENTS", commonCodes);
        }
    }

    [Theory]
    [InlineData("2026-08-15", true, false)]   // Start of year window (2026-09-01 +/- 60 days)
    [InlineData("2026-12-22", false, false)]  // Mid-year
    [InlineData("2027-05-15", false, true)]   // End of year window (2027-06-30 +/- 60 days)
    public async Task SeasonalFeatures_FollowAcademicYearWindow_EvenForAdmin(string dateStr, bool expectStartOfYear, bool expectEndOfYear)
    {
        var dbName = $"{nameof(SeasonalFeatures_FollowAcademicYearWindow_EvenForAdmin)}_{dateStr}";
        await using var db = CreateInMemoryContext(dbName);
        db.AcademicYears.Add(CreateStandardYear());
        await db.SaveChangesAsync();

        var today = DateTime.Parse(dateStr);
        var service = new FeatureNavigationService(db, NullLogger<FeatureNavigationService>.Instance, () => today);
        var admin = BuildPrincipal(1, UserRole.Admin, "admin");

        var vm = await service.GetAuthorizedWorkspaceAsync(admin, "SACRAMENT");
        var allVisible = vm.Masters.SelectMany(m => m.Features).Select(f => f.FeatureCode).ToHashSet();

        Assert.Equal(expectStartOfYear, allVisible.Contains("SAC_ADMISSIONS"));
        Assert.Equal(expectEndOfYear, allVisible.Contains("SAC_PROMOTION"));
        Assert.Equal(expectEndOfYear, allVisible.Contains("GOV_ROTATION"));

        var activeSeasonal = await service.GetSeasonallyActiveFeatureCodesAsync();
        Assert.Equal(expectStartOfYear, activeSeasonal.Contains("COM_REGISTRATION"));
        Assert.Equal(expectStartOfYear, activeSeasonal.Contains("COM_REG_STATUS"));
        Assert.Equal(expectStartOfYear, activeSeasonal.Contains("SAC_ADMISSIONS"));
        Assert.Equal(expectEndOfYear, activeSeasonal.Contains("SAC_PROMOTION"));
        Assert.Equal(expectEndOfYear, activeSeasonal.Contains("GOV_ROTATION"));
    }

    [Fact]
    public async Task SeasonalFallback_WithoutCurrentAcademicYear_UsesDefaultMonths()
    {
        await using var db = CreateInMemoryContext(nameof(SeasonalFallback_WithoutCurrentAcademicYear_UsesDefaultMonths));
        var ruleStart = new FeaturePermissionRule { FeatureCode = "SAC_ADMISSIONS", SeasonMode = FeatureSeasonMode.StartOfYear, IsEnabled = true };
        var ruleEnd = new FeaturePermissionRule { FeatureCode = "SAC_PROMOTION", SeasonMode = FeatureSeasonMode.EndOfYear, IsEnabled = true };
        var ruleCustom = new FeaturePermissionRule
        {
            FeatureCode = "CUSTOM_TEST",
            SeasonMode = FeatureSeasonMode.CustomRange,
            VisibleFromDate = new DateTime(2026, 12, 1),
            VisibleToDate = new DateTime(2026, 12, 31),
            IsEnabled = true
        };

        Assert.True(FeatureNavigationService.IsRuleInSeason(ruleStart, null, new DateTime(2026, 8, 1)));
        Assert.False(FeatureNavigationService.IsRuleInSeason(ruleStart, null, new DateTime(2026, 12, 15)));

        Assert.True(FeatureNavigationService.IsRuleInSeason(ruleEnd, null, new DateTime(2027, 5, 1)));
        Assert.False(FeatureNavigationService.IsRuleInSeason(ruleEnd, null, new DateTime(2026, 12, 15)));

        Assert.True(FeatureNavigationService.IsRuleInSeason(ruleCustom, null, new DateTime(2026, 12, 22)));
        Assert.False(FeatureNavigationService.IsRuleInSeason(ruleCustom, null, new DateTime(2027, 1, 5)));
    }

    [Fact]
    public async Task UpdatePermissionRulesBatch_PersistsSeasonalSettings_ValidatesRange_AndClearsDatesOnAlways()
    {
        await using var db = CreateInMemoryContext(nameof(UpdatePermissionRulesBatch_PersistsSeasonalSettings_ValidatesRange_AndClearsDatesOnAlways));
        var service = new FeatureNavigationService(db, NullLogger<FeatureNavigationService>.Instance, () => new DateTime(2026, 12, 22));
        await service.EnsureDefaultRulesSeededAsync();

        var rule = await db.FeaturePermissionRules.FirstAsync(r => r.FeatureCode == "SAC_ADMISSIONS");

        // Invalid range rejected
        var invalidRes = await service.UpdatePermissionRulesBatchAsync(new List<SaveFeaturePermissionItemDto>
        {
            new()
            {
                Id = rule.Id,
                AllowedRoles = new List<string> { UserRole.Admin },
                IsEnabled = true,
                SortOrder = 4,
                SeasonMode = FeatureSeasonMode.CustomRange,
                VisibleFromDate = new DateTime(2026, 12, 31),
                VisibleToDate = new DateTime(2026, 12, 1)
            }
        }, "Admin", "127.0.0.1");
        Assert.False(invalidRes.Success);

        // Valid custom range persisted
        var validRes = await service.UpdatePermissionRulesBatchAsync(new List<SaveFeaturePermissionItemDto>
        {
            new()
            {
                Id = rule.Id,
                AllowedRoles = new List<string> { UserRole.Admin, UserRole.ExecutiveBoard },
                IsEnabled = true,
                SortOrder = 4,
                SeasonMode = FeatureSeasonMode.CustomRange,
                VisibleFromDate = new DateTime(2026, 12, 1),
                VisibleToDate = new DateTime(2026, 12, 31)
            }
        }, "Admin", "127.0.0.1");
        Assert.True(validRes.Success);

        var updated = await db.FeaturePermissionRules.AsNoTracking().FirstAsync(r => r.Id == rule.Id);
        Assert.Equal(FeatureSeasonMode.CustomRange, updated.SeasonMode);
        Assert.Equal(new DateTime(2026, 12, 1), updated.VisibleFromDate);
        Assert.Equal(new DateTime(2026, 12, 31), updated.VisibleToDate);

        // Switching back to ALWAYS clears date range
        var alwaysRes = await service.UpdatePermissionRulesBatchAsync(new List<SaveFeaturePermissionItemDto>
        {
            new()
            {
                Id = rule.Id,
                AllowedRoles = new List<string> { UserRole.Admin, UserRole.ExecutiveBoard },
                IsEnabled = true,
                SortOrder = 4,
                SeasonMode = FeatureSeasonMode.Always,
                VisibleFromDate = new DateTime(2026, 12, 1),
                VisibleToDate = new DateTime(2026, 12, 31)
            }
        }, "Admin", "127.0.0.1");
        Assert.True(alwaysRes.Success);

        var cleared = await db.FeaturePermissionRules.AsNoTracking().FirstAsync(r => r.Id == rule.Id);
        Assert.Equal(FeatureSeasonMode.Always, cleared.SeasonMode);
        Assert.Null(cleared.VisibleFromDate);
        Assert.Null(cleared.VisibleToDate);
    }

    [Fact]
    public void HangfireEntry_RemovedFromDesktopLayoutDropdown_PresentInLogsView()
    {
        var repoRoot = FindRepoRoot();
        var layoutPath = Path.Combine(repoRoot, "ManagerStudentCaltholic", "Views", "Shared", "_Layout.cshtml");
        var logsPath = Path.Combine(repoRoot, "ManagerStudentCaltholic", "Views", "Logs", "Index.cshtml");
        var academicGuidePath = Path.Combine(repoRoot, "ManagerStudentCaltholic", "Views", "Home", "Guides", "_GuideAcademic.cshtml");

        var layoutContent = File.ReadAllText(layoutPath);
        var logsContent = File.ReadAllText(logsPath);
        var academicGuideContent = File.ReadAllText(academicGuidePath);

        Assert.DoesNotContain("/Admin/Hangfire", layoutContent);
        Assert.Contains("/Admin/Hangfire", logsContent);
        Assert.DoesNotContain("href=\"/Attendance/Index\"", academicGuideContent);
    }

    [Fact]
    public async Task EnsureDefaultRulesSeeded_MovesDashboardToTopOfCommon_AndReindexesGovernance()
    {
        await using var db = CreateInMemoryContext(nameof(EnsureDefaultRulesSeeded_MovesDashboardToTopOfCommon_AndReindexesGovernance));

        db.FeaturePermissionRules.AddRange(
            new FeaturePermissionRule { FeatureCode = "GOV_DASHBOARD", MasterCode = "GOVERNANCE", DisplayName = "Dashboard", TargetUrl = "/Dashboard/Index", AllowedRolesCsv = "Admin,SpiritualDirector,ExecutiveBoard,BranchHead", SortOrder = 1, IsEnabled = true },
            new FeaturePermissionRule { FeatureCode = "GOV_USERS", MasterCode = "GOVERNANCE", DisplayName = "Users", AllowedRolesCsv = "Admin,ExecutiveBoard", SortOrder = 2, IsEnabled = true },
            new FeaturePermissionRule { FeatureCode = "COM_ANNOUNCEMENTS", MasterCode = "COMMON", DisplayName = "Announcements", AllowedRolesCsv = "Admin,Teacher", SortOrder = 4, IsEnabled = true }
        );
        await db.SaveChangesAsync();

        var service = new FeatureNavigationService(db, NullLogger<FeatureNavigationService>.Instance, () => new DateTime(2026, 12, 22));
        await service.EnsureDefaultRulesSeededAsync();

        var rules = await db.FeaturePermissionRules.AsNoTracking().ToDictionaryAsync(r => r.FeatureCode);

        Assert.Equal("COMMON", rules["GOV_DASHBOARD"].MasterCode);
        Assert.Equal(1, rules["GOV_DASHBOARD"].SortOrder);
        Assert.Equal(2, rules["COM_ANNOUNCEMENTS"].SortOrder);
        Assert.Equal(3, rules["COM_PARENT_MSG"].SortOrder);
        Assert.Equal(4, rules["COM_LOOKUP"].SortOrder);
        Assert.Equal(5, rules["COM_REGISTRATION"].SortOrder);
        Assert.Equal(6, rules["COM_REG_STATUS"].SortOrder);

        Assert.Equal(1, rules["GOV_USERS"].SortOrder);
        Assert.Equal(2, rules["GOV_ROTATION"].SortOrder);
        Assert.Equal(3, rules["GOV_FEATURE_PERMS"].SortOrder);
        Assert.Equal(4, rules["GOV_ACADEMIC_YEARS"].SortOrder);
        Assert.Equal(5, rules["GOV_POPUP_MANAGER"].SortOrder);
        Assert.Equal(6, rules["GOV_SYSTEM_LOGS"].SortOrder);
    }

    [Fact]
    public async Task CommonWorkspace_ShowsDashboardFirstForLeadership_HidesForOthers()
    {
        await using var db = CreateInMemoryContext(nameof(CommonWorkspace_ShowsDashboardFirstForLeadership_HidesForOthers));
        db.AcademicYears.Add(CreateStandardYear());
        await db.SaveChangesAsync();

        var service = new FeatureNavigationService(db, NullLogger<FeatureNavigationService>.Instance, () => new DateTime(2026, 12, 22));

        foreach (var leadRole in new[] { UserRole.Admin, UserRole.SpiritualDirector, UserRole.ExecutiveBoard, UserRole.BranchHead })
        {
            var vm = await service.GetAuthorizedWorkspaceAsync(BuildPrincipal(10, leadRole, leadRole), "COMMON");
            var commonFeatures = vm.Masters.Single(m => m.MasterCode == "COMMON").Features;
            Assert.NotEmpty(commonFeatures);
            Assert.Equal("GOV_DASHBOARD", commonFeatures.First().FeatureCode);
        }

        foreach (var otherRole in new[] { UserRole.Teacher, UserRole.ProbationaryTeacher, UserRole.Parent })
        {
            var vm = await service.GetAuthorizedWorkspaceAsync(BuildPrincipal(20, otherRole, otherRole), "COMMON");
            var commonCodes = vm.Masters.Single(m => m.MasterCode == "COMMON").Features.Select(f => f.FeatureCode).ToHashSet();
            Assert.DoesNotContain("GOV_DASHBOARD", commonCodes);
        }

        var guestVm = await service.GetAuthorizedWorkspaceAsync(new ClaimsPrincipal(new ClaimsIdentity()), "COMMON");
        var guestCodes = guestVm.Masters.Single(m => m.MasterCode == "COMMON").Features.Select(f => f.FeatureCode).ToHashSet();
        Assert.DoesNotContain("GOV_DASHBOARD", guestCodes);
    }

    [Fact]
    public void Layouts_SyncProbationaryTeacherInIsStaff_AndPromoteDashboard()
    {
        var repoRoot = FindRepoRoot();
        var layoutContent = File.ReadAllText(Path.Combine(repoRoot, "ManagerStudentCaltholic", "Views", "Shared", "_Layout.cshtml"));
        var mobileHeaderContent = File.ReadAllText(Path.Combine(repoRoot, "ManagerStudentCaltholic", "Views", "Shared", "_LayoutMobileHeader.cshtml"));
        var mobileBottomContent = File.ReadAllText(Path.Combine(repoRoot, "ManagerStudentCaltholic", "Views", "Shared", "_LayoutMobileBottomNav.cshtml"));

        // 1. All three layouts include ProbationaryTeacher in isStaff
        Assert.Contains("User.IsInRole(UserRole.ProbationaryTeacher)", layoutContent);
        Assert.Contains("User.IsInRole(UserRole.ProbationaryTeacher)", mobileHeaderContent);
        Assert.Contains("User.IsInRole(UserRole.ProbationaryTeacher)", mobileBottomContent);

        // 2. Desktop sidebar places Dashboard before collapseKhac (top-level item)
        var dashIdx = layoutContent.IndexOf("asp-controller=\"Dashboard\" asp-action=\"Index\"", StringComparison.Ordinal);
        var khacIdx = layoutContent.IndexOf("id=\"collapseKhac\"", StringComparison.Ordinal);
        Assert.True(dashIdx > 0 && khacIdx > 0 && dashIdx < khacIdx);
        Assert.Equal(-1, layoutContent.IndexOf("asp-controller=\"Dashboard\" asp-action=\"Index\"", khacIdx, StringComparison.Ordinal));

        // 3. Mobile header places Executive Dashboard in Lối Tắt Nhanh before Quản Trị Hệ Thống
        var mobDashIdx = mobileHeaderContent.IndexOf("asp-controller=\"Dashboard\" asp-action=\"Index\"", StringComparison.Ordinal);
        var mobGovIdx = mobileHeaderContent.IndexOf("Quản Trị Hệ Thống", StringComparison.Ordinal);
        Assert.True(mobDashIdx > 0 && mobGovIdx > 0 && mobDashIdx < mobGovIdx);
    }

    [Fact]
    public async Task EnsureDefaultRulesSeeded_AppliesSection23Ordering_AndSeedsPrintReportsExcludingProbationaryTeacher()
    {
        await using var db = CreateInMemoryContext(nameof(EnsureDefaultRulesSeeded_AppliesSection23Ordering_AndSeedsPrintReportsExcludingProbationaryTeacher));
        var service = new FeatureNavigationService(db, NullLogger<FeatureNavigationService>.Instance, () => new DateTime(2026, 12, 22));
        await service.EnsureDefaultRulesSeededAsync();

        var rules = await db.FeaturePermissionRules.AsNoTracking().ToDictionaryAsync(r => r.FeatureCode);

        // ATTENDANCE
        Assert.Equal(1, rules["ATT_QR_SCAN"].SortOrder);
        Assert.Equal(2, rules["ATT_CLASS_BOOK"].SortOrder);
        Assert.Equal(3, rules["ATT_ABSENCE_REQ"].SortOrder);
        Assert.Equal(4, rules["ATT_MASS_CAMPAIGN"].SortOrder);
        Assert.Equal(5, rules["ATT_MONTHLY_STAT"].SortOrder);
        Assert.Equal(6, rules["ATT_STATISTICS"].SortOrder);

        // ACADEMIC
        Assert.Equal(1, rules["ACD_STUDENTS"].SortOrder);
        Assert.Equal(2, rules["ACD_CLASSES"].SortOrder);
        Assert.Equal(3, rules["ACD_LESSON_PLANS"].SortOrder);
        Assert.Equal(4, rules["ACD_FACILITIES"].SortOrder);
        Assert.Equal(5, rules["ACD_GRADEBOOK"].SortOrder);
        Assert.Equal(6, rules["ACD_ATTENDANCE_SCORE_REVIEW"].SortOrder);
        Assert.Equal(7, rules["ACD_PRINT_REPORTS"].SortOrder);
        Assert.DoesNotContain(UserRole.ProbationaryTeacher, rules["ACD_PRINT_REPORTS"].AllowedRolesCsv, StringComparison.OrdinalIgnoreCase);

        // Re-running seed must still NOT copy ProbationaryTeacher into ACD_PRINT_REPORTS
        await service.EnsureDefaultRulesSeededAsync();
        var printRule = await db.FeaturePermissionRules.AsNoTracking().FirstAsync(r => r.FeatureCode == "ACD_PRINT_REPORTS");
        Assert.DoesNotContain(UserRole.ProbationaryTeacher, printRule.AllowedRolesCsv, StringComparison.OrdinalIgnoreCase);

        // SACRAMENT
        Assert.Equal(1, rules["SAC_REGISTRY"].SortOrder);
        Assert.Equal(2, rules["SAC_EVALUATION"].SortOrder);
        Assert.Equal(3, rules["SAC_ADMISSIONS"].SortOrder);
        Assert.Equal(4, rules["SAC_PROMOTION"].SortOrder);

        // GOVERNANCE
        Assert.Equal(1, rules["GOV_USERS"].SortOrder);
        Assert.Equal(2, rules["GOV_ROTATION"].SortOrder);
        Assert.Equal(3, rules["GOV_FEATURE_PERMS"].SortOrder);
        Assert.Equal(4, rules["GOV_ACADEMIC_YEARS"].SortOrder);
        Assert.Equal(5, rules["GOV_POPUP_MANAGER"].SortOrder);
        Assert.Equal(6, rules["GOV_SYSTEM_LOGS"].SortOrder);
    }

    [Fact]
    public async Task WorkspaceCards_AssignExpectedGroupTitles_AcrossAttendanceAcademicSacramentGovernance()
    {
        await using var db = CreateInMemoryContext(nameof(WorkspaceCards_AssignExpectedGroupTitles_AcrossAttendanceAcademicSacramentGovernance));
        db.AcademicYears.Add(CreateStandardYear());
        await db.SaveChangesAsync();

        // Start-of-year so SAC_ADMISSIONS is visible
        var service = new FeatureNavigationService(db, NullLogger<FeatureNavigationService>.Instance, () => new DateTime(2026, 8, 15));
        var adminVm = await service.GetAuthorizedWorkspaceAsync(BuildPrincipal(1, UserRole.Admin, "admin"), "ACADEMIC");

        var byCode = adminVm.Masters.SelectMany(m => m.Features).ToDictionary(f => f.FeatureCode);

        Assert.Equal("Tác Vụ Điểm Danh Thường Xuyên", byCode["ATT_QR_SCAN"].GroupTitle);
        Assert.Equal("Tác Vụ Điểm Danh Thường Xuyên", byCode["ATT_ABSENCE_REQ"].GroupTitle);
        Assert.Equal("Chiến Dịch & Thống Kê Chuyên Cần", byCode["ATT_MASS_CAMPAIGN"].GroupTitle);

        Assert.Equal("Nhóm Lớp Học & Thiếu Nhi", byCode["ACD_STUDENTS"].GroupTitle);
        Assert.Equal("Nhóm Sổ Điểm & In Ấn Báo Cáo", byCode["ACD_GRADEBOOK"].GroupTitle);
        Assert.Equal("Nhóm Sổ Điểm & In Ấn Báo Cáo", byCode["ACD_PRINT_REPORTS"].GroupTitle);

        Assert.Equal("Sổ Bộ & Xét Duyệt Bí Tích", byCode["SAC_REGISTRY"].GroupTitle);
        Assert.Equal("Tác Vụ Theo Mùa (Đầu & Cuối Năm)", byCode["SAC_ADMISSIONS"].GroupTitle);

        Assert.Equal("Nhóm Nhân Sự & Phân Quyền", byCode["GOV_USERS"].GroupTitle);
        Assert.Equal("Nhóm Cấu Hình & Hệ Thống", byCode["GOV_SYSTEM_LOGS"].GroupTitle);
    }

    [Fact]
    public async Task PrintReportsController_Index_FiltersClassesByRole()
    {
        await using var db = CreateInMemoryContext(nameof(PrintReportsController_Index_FiltersClassesByRole));
        var year = CreateStandardYear();
        db.AcademicYears.Add(year);

        var classA = new ClassRoom { Id = 1, Name = "Thêm Sức 3A", GradeLevel = "Thêm Sức", AcademicYearId = year.Id };
        var classB = new ClassRoom { Id = 2, Name = "Khai Tâm 1A", GradeLevel = "Khai Tâm", AcademicYearId = year.Id };
        db.Classes.AddRange(classA, classB);

        var teacher = new User { Id = 42, Username = "glv1", PasswordHash = "x", FirstName = "GLV", Role = UserRole.Teacher, IsActive = true };
        db.Users.Add(teacher);
        db.ClassTeachers.Add(new ClassTeacher { ClassRoomId = classA.Id, UserId = teacher.Id, RoleInClass = "HEAD" });
        await db.SaveChangesAsync();

        var controller = new PrintReportsController(db, new GradeCalculationService());

        // Admin sees all classes
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = BuildPrincipal(1, UserRole.Admin, "admin") }
        };
        var adminResult = Assert.IsType<ViewResult>(await controller.Index());
        var adminVm = Assert.IsType<PrintReportsIndexViewModel>(adminResult.Model);
        Assert.Equal(2, adminVm.Classes.Count);
        Assert.True(adminVm.Classes.Single(c => c.Id == classA.Id).IsSacramentClass);
        Assert.False(adminVm.Classes.Single(c => c.Id == classB.Id).IsSacramentClass);

        // Teacher sees only assigned class
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = BuildPrincipal(42, UserRole.Teacher, "glv1") }
        };
        var teacherResult = Assert.IsType<ViewResult>(await controller.Index());
        var teacherVm = Assert.IsType<PrintReportsIndexViewModel>(teacherResult.Model);
        Assert.Single(teacherVm.Classes);
        Assert.Equal(classA.Id, teacherVm.Classes[0].Id);
        Assert.Equal(classA.Id, teacherVm.SelectedClassId);
    }

    [Fact]
    public void AppVersionInfo_ParsesInformationalVersion_AndVersionIsRenderedInViews()
    {
        var (v1, h1) = AppVersionInfo.ParseInformationalVersion("3.5.0+abcdef1234567890");
        Assert.Equal("3.5.0", v1);
        Assert.Equal("abcdef1", h1);

        var (v2, h2) = AppVersionInfo.ParseInformationalVersion("3.5.0");
        Assert.Equal("3.5.0", v2);
        Assert.Null(h2);

        var (v3, h3) = AppVersionInfo.ParseInformationalVersion(null);
        Assert.Equal("1.0.0", v3);
        Assert.Null(h3);

        Assert.StartsWith("v3.5.0", AppVersionInfo.DisplayText);

        var repoRoot = FindRepoRoot();
        Assert.Contains("AppVersionInfo", File.ReadAllText(Path.Combine(repoRoot, "ManagerStudentCaltholic", "Views", "Shared", "_Layout.cshtml")));
        Assert.Contains("AppVersionInfo", File.ReadAllText(Path.Combine(repoRoot, "ManagerStudentCaltholic", "Views", "Shared", "_LayoutMobileHeader.cshtml")));
        Assert.Contains("AppVersionInfo", File.ReadAllText(Path.Combine(repoRoot, "ManagerStudentCaltholic", "Views", "Home", "Index.cshtml")));
        Assert.Contains("AppVersionInfo", File.ReadAllText(Path.Combine(repoRoot, "ManagerStudentCaltholic", "Views", "Logs", "Index.cshtml")));
        Assert.Contains("AppVersionInfo.DisplayText", File.ReadAllText(Path.Combine(repoRoot, "ManagerStudentCaltholic", "Program.cs")));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ManagerStudentCaltholic.sln")) ||
                Directory.Exists(Path.Combine(dir.FullName, "ManagerStudentCaltholic", "Views")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root directory.");
    }
}
