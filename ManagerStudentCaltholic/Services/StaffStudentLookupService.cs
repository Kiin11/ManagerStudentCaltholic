using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ManagerStudentCaltholic.Services
{
    public class StaffStudentLookupService : IStaffStudentLookupService
    {
        private readonly ParishDbContext _context;
        private readonly IGradeCalculationService _gradeCalcService;
        private readonly ILogger<StaffStudentLookupService> _logger;
        private readonly ICacheService? _cache;

        public StaffStudentLookupService(
            ParishDbContext context,
            IGradeCalculationService gradeCalcService,
            ILogger<StaffStudentLookupService> logger,
            ICacheService? cache = null)
        {
            _context = context;
            _gradeCalcService = gradeCalcService;
            _logger = logger;
            _cache = cache;
        }

        private sealed class StudentSearchIndexEntry
        {
            public long StudentId { get; set; }
            public string StudentCode { get; set; } = string.Empty;
            public string ChristianName { get; set; } = string.Empty;
            public string FullName { get; set; } = string.Empty;
            public string NormalizedSearchText { get; set; } = string.Empty;
            public string Gender { get; set; } = "Nam";
            public DateTime DateOfBirth { get; set; }
            public List<int> EnrolledClassIds { get; set; } = new();
            public string? CurrentClassName { get; set; }
            public string? CurrentAcademicYearName { get; set; }
        }

        private async Task<AcademicYear?> GetCurrentAcademicYearCachedAsync()
        {
            if (_cache != null)
            {
                return await _cache.GetOrSetAsync(
                    CacheKeys.CurrentAcademicYear,
                    async () => await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent),
                    TimeSpan.FromHours(12));
            }
            return await _context.AcademicYears.AsNoTracking().FirstOrDefaultAsync(y => y.IsCurrent);
        }

        public async Task<List<LookupViewOption>> GetViewOptionsAsync()
        {
            if (_cache != null)
            {
                var cached = await _cache.GetAsync<List<LookupViewOption>>(CacheKeys.LookupViewOptions);
                if (cached is { Count: > 0 })
                {
                    return cached;
                }
            }

            var options = await _context.LookupViewOptions
                .AsNoTracking()
                .Where(o => o.IsActive)
                .OrderBy(o => o.SortOrder)
                .ToListAsync();

            if (!options.Any())
            {
                // Fallback default 4 options if database not yet migrated
                options = new List<LookupViewOption>
                {
                    new() { Id = 1, OptionCode = "OVERVIEW", DisplayName = "Tổng quan", Description = "Hồ sơ cá nhân, phân bổ lớp học & tóm tắt tình trạng hiện tại", IconClass = "bi-person-badge", BadgeColor = "primary", SortOrder = 1, IsActive = true },
                    new() { Id = 2, OptionCode = "ATTENDANCE_DETAIL", DisplayName = "Chuyên cần & Chiến dịch", Description = "Lễ Chúa Nhật & Thứ Năm gần nhất, giờ học & Chiến dịch đi lễ 1 tháng", IconClass = "bi-calendar-check", BadgeColor = "success", SortOrder = 2, IsActive = true },
                    new() { Id = 3, OptionCode = "ACADEMIC_2Y_SACRAMENT", DisplayName = "Lịch sử 2 năm & Bí tích", Description = "ĐTB cả năm, tỷ lệ chuyên cần 2 năm trước, bảng điểm & mốc Bí tích", IconClass = "bi-journal-bookmark", BadgeColor = "warning", SortOrder = 3, IsActive = true },
                    new() { Id = 4, OptionCode = "PARENT_CONTACT", DisplayName = "Liên hệ phụ huynh", Description = "Thông tin liên hệ phụ huynh, địa chỉ & mẫu soạn tin nhắn Zalo/SMS", IconClass = "bi-telephone", BadgeColor = "info", SortOrder = 4, IsActive = true }
                };
            }

            if (_cache != null)
            {
                await _cache.SetAsync(CacheKeys.LookupViewOptions, options, TimeSpan.FromHours(1));
            }

            return options;
        }

        public Task<List<StaffStudentQuickSearchResultDto>> SearchStudentsQuickAsync(string keyword, int limit = 8)
        {
            return SearchStudentsQuickInternalAsync(keyword, hasFullAccess: true, authorizedClassIds: null, limit);
        }

        public async Task<List<StaffStudentQuickSearchResultDto>> SearchStudentsQuickAsync(string keyword, ClaimsPrincipal caller, int limit = 8)
        {
            var (hasFullAccess, authorizedClassIds) = await ResolveCallerScopeAsync(caller);
            return await SearchStudentsQuickInternalAsync(keyword, hasFullAccess, authorizedClassIds, limit);
        }

        public async Task<bool> CanCallerAccessStudentAsync(ClaimsPrincipal caller, long studentId)
        {
            if (studentId <= 0)
                return false;

            var (hasFullAccess, authorizedClassIds) = await ResolveCallerScopeAsync(caller);
            if (hasFullAccess)
                return true;

            if (authorizedClassIds.Count == 0)
                return false;

            return await _context.Enrollments
                .AsNoTracking()
                .AnyAsync(e => e.StudentId == studentId && authorizedClassIds.Contains(e.ClassRoomId));
        }

        private async Task<(bool HasFullAccess, HashSet<int> AuthorizedClassIds)> ResolveCallerScopeAsync(ClaimsPrincipal? caller)
        {
            if (caller?.Identity == null || !caller.Identity.IsAuthenticated)
                return (false, new HashSet<int>());

            if (caller.IsInRole(UserRole.Admin) ||
                caller.IsInRole(UserRole.SpiritualDirector) ||
                caller.IsInRole(UserRole.ExecutiveBoard))
            {
                return (true, new HashSet<int>());
            }

            var currentYear = await GetCurrentAcademicYearCachedAsync();
            int? currentYearId = currentYear?.Id;

            if (!currentYearId.HasValue)
                return (false, new HashSet<int>());

            if (caller.IsInRole(UserRole.BranchHead))
            {
                var managedGrade = caller.FindFirst("ManagedGradeLevel")?.Value?.Trim();
                if (string.IsNullOrWhiteSpace(managedGrade))
                    return (false, new HashSet<int>());

                var gradeLower = managedGrade.ToLowerInvariant();
                var classIds = await _context.Classes
                    .AsNoTracking()
                    .Where(c => c.AcademicYearId == currentYearId.Value && c.GradeLevel.ToLower() == gradeLower)
                    .Select(c => c.Id)
                    .ToListAsync();

                return (false, classIds.ToHashSet());
            }

            if (caller.IsInRole(UserRole.Teacher) || caller.IsInRole(UserRole.ProbationaryTeacher))
            {
                var userIdStr = caller.FindFirstValue(ClaimTypes.NameIdentifier);
                if (!long.TryParse(userIdStr, out var userId) || userId <= 0)
                    return (false, new HashSet<int>());

                bool isProbationary = caller.IsInRole(UserRole.ProbationaryTeacher);
                var teacherRows = await _context.ClassTeachers
                    .AsNoTracking()
                    .Where(ct => ct.UserId == userId
                        && ct.AcademicYearId == currentYearId.Value
                        && ct.ClassRoom.AcademicYearId == currentYearId.Value
                        && ct.ClassRoom.AcademicYear.IsCurrent)
                    .Select(ct => new
                    {
                        ct.ClassRoomId,
                        ct.ClassRoom.Session,
                        ct.ClassRoom.GradeLevel
                    })
                    .ToListAsync();

                var classIds = teacherRows
                    .Where(r => !isProbationary || !GradeLevel.IsAfternoonSession(r.Session, r.GradeLevel))
                    .Select(r => r.ClassRoomId)
                    .ToHashSet();

                return (false, classIds);
            }

            return (false, new HashSet<int>());
        }

        private async Task<List<StudentSearchIndexEntry>> GetActiveStudentSearchDirectoryAsync()
        {
            if (_cache != null)
            {
                var cached = await _cache.GetAsync<List<StudentSearchIndexEntry>>(CacheKeys.StaffQuickSearchDirectory);
                if (cached != null)
                {
                    return cached;
                }
            }

            var currentAcademicYear = await GetCurrentAcademicYearCachedAsync();
            var currentYearId = currentAcademicYear?.Id ?? 0;

            var students = await _context.Students
                .AsNoTracking()
                .Where(s => s.IsActive && !s.IsDeleted)
                .Select(s => new
                {
                    s.Id,
                    s.StudentCode,
                    s.ChristianName,
                    s.FirstName,
                    s.LastName,
                    s.Gender,
                    s.DateOfBirth
                })
                .ToListAsync();

            var enrollments = await _context.Enrollments
                .AsNoTracking()
                .Select(e => new
                {
                    e.StudentId,
                    e.ClassRoomId,
                    ClassName = e.ClassRoom.Name,
                    e.ClassRoom.AcademicYearId,
                    YearName = e.ClassRoom.AcademicYear.Name,
                    IsCurrentYear = e.ClassRoom.AcademicYear.IsCurrent,
                    e.EnrolledAt
                })
                .ToListAsync();

            var enrollmentsByStudent = enrollments.ToLookup(e => e.StudentId);
            var directory = new List<StudentSearchIndexEntry>(students.Count);

            foreach (var s in students)
            {
                var stuEnrollments = enrollmentsByStudent[s.Id].ToList();
                var currentEnrollment = stuEnrollments
                    .OrderByDescending(e => (currentYearId > 0 && e.AcademicYearId == currentYearId) || e.IsCurrentYear ? 1 : 0)
                    .ThenByDescending(e => e.EnrolledAt)
                    .FirstOrDefault();

                var fullName = $"{s.FirstName} {s.LastName}".Trim();
                var normalized = VietnameseStringHelper.RemoveDiacritics($"{s.StudentCode} {s.ChristianName} {fullName}");

                directory.Add(new StudentSearchIndexEntry
                {
                    StudentId = s.Id,
                    StudentCode = s.StudentCode,
                    ChristianName = s.ChristianName,
                    FullName = fullName,
                    NormalizedSearchText = normalized,
                    Gender = s.Gender ?? "Nam",
                    DateOfBirth = s.DateOfBirth,
                    EnrolledClassIds = stuEnrollments.Select(e => e.ClassRoomId).Distinct().ToList(),
                    CurrentClassName = currentEnrollment?.ClassName,
                    CurrentAcademicYearName = currentEnrollment?.YearName ?? currentAcademicYear?.Name
                });
            }

            if (_cache != null)
            {
                await _cache.SetAsync(CacheKeys.StaffQuickSearchDirectory, directory, TimeSpan.FromMinutes(5));
            }

            return directory;
        }

        private async Task<List<StaffStudentQuickSearchResultDto>> SearchStudentsQuickInternalAsync(
            string keyword,
            bool hasFullAccess,
            HashSet<int>? authorizedClassIds,
            int limit)
        {
            var results = new List<StaffStudentQuickSearchResultDto>();
            if (string.IsNullOrWhiteSpace(keyword))
                return results;

            if (!hasFullAccess && (authorizedClassIds == null || authorizedClassIds.Count == 0))
                return results;

            var cleanKeyword = keyword.Trim();
            var lowerKeyword = cleanKeyword.ToLowerInvariant();
            var noDiacriticsKeyword = VietnameseStringHelper.RemoveDiacritics(cleanKeyword);

            // Performance Optimization: Search against cached lightweight projection directory (0 DB SplitQueries per keystroke + covers ALL students > 200 with diacritic-insensitive search!)
            var directory = await GetActiveStudentSearchDirectoryAsync();

            var matchedStudentIds = new HashSet<long>();
            var matchedEntries = new List<(StudentSearchIndexEntry Entry, bool IsHistorical, string? HistoricalCode)>(limit);

            // 1. Khớp trực tiếp trên mã hiện tại, Tên Thánh, Họ tên (có dấu & không dấu)
            foreach (var entry in directory)
            {
                if (!hasFullAccess && !entry.EnrolledClassIds.Any(cid => authorizedClassIds!.Contains(cid)))
                    continue;

                bool isMatch =
                    entry.StudentCode.Contains(cleanKeyword, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(noDiacriticsKeyword) && entry.NormalizedSearchText.Contains(noDiacriticsKeyword, StringComparison.Ordinal)) ||
                    entry.FullName.Contains(cleanKeyword, StringComparison.OrdinalIgnoreCase) ||
                    entry.ChristianName.Contains(cleanKeyword, StringComparison.OrdinalIgnoreCase);

                if (isMatch && matchedStudentIds.Add(entry.StudentId))
                {
                    matchedEntries.Add((entry, false, null));
                    if (matchedEntries.Count >= limit)
                        break;
                }
            }

            // 2. Chỉ truy vấn StudentCodeHistories khi còn chỗ hoặc từ khóa có chữ số (giống mã học sinh năm cũ)
            if (matchedEntries.Count < limit || cleanKeyword.Any(char.IsDigit))
            {
                var matchedHistories = await _context.StudentCodeHistories
                    .AsNoTracking()
                    .Where(h => h.OriginalCode.ToLower().Contains(lowerKeyword) ||
                                h.ArchivedYearCode.ToLower().Contains(lowerKeyword) ||
                                h.NewCode.ToLower().Contains(lowerKeyword))
                    .OrderByDescending(h => h.ChangedAt)
                    .Select(h => new { h.StudentId, h.OriginalCode, h.ArchivedYearCode })
                    .Take(limit)
                    .ToListAsync();

                if (matchedHistories.Count > 0)
                {
                    var dirMap = directory.ToDictionary(d => d.StudentId);
                    foreach (var h in matchedHistories)
                    {
                        if (matchedEntries.Count >= limit) break;
                        if (matchedStudentIds.Contains(h.StudentId)) continue;
                        if (!dirMap.TryGetValue(h.StudentId, out var entry)) continue;
                        if (!hasFullAccess && !entry.EnrolledClassIds.Any(cid => authorizedClassIds!.Contains(cid))) continue;

                        if (matchedStudentIds.Add(entry.StudentId))
                        {
                            bool isHistorical = !string.Equals(entry.StudentCode, cleanKeyword, StringComparison.OrdinalIgnoreCase);
                            matchedEntries.Add((entry, isHistorical, isHistorical ? (h.OriginalCode ?? h.ArchivedYearCode) : null));
                        }
                    }
                }
            }

            foreach (var (entry, isHistorical, histCode) in matchedEntries.Take(limit))
            {
                results.Add(new StaffStudentQuickSearchResultDto
                {
                    StudentId = entry.StudentId,
                    StudentCode = entry.StudentCode,
                    ChristianName = entry.ChristianName,
                    FullName = entry.FullName,
                    Gender = entry.Gender,
                    DateOfBirth = entry.DateOfBirth,
                    CurrentClassName = entry.CurrentClassName,
                    CurrentAcademicYearName = entry.CurrentAcademicYearName,
                    IsHistoricalMatch = isHistorical,
                    MatchedHistoricalCode = histCode
                });
            }

            return results;
        }

        public async Task<StaffStudent360DetailDto?> GetStudent360DetailAsync(long studentId, string selectedOption = "OVERVIEW")
        {
            var student = await _context.Students
                .AsNoTracking()
                .Include(s => s.Enrollments)
                    .ThenInclude(e => e.ClassRoom)
                        .ThenInclude(c => c.AcademicYear)
                .Include(s => s.Enrollments)
                    .ThenInclude(e => e.GradeRecords)
                        .ThenInclude(g => g.GradeConfiguration)
                .AsSplitQuery()
                .FirstOrDefaultAsync(s => s.Id == studentId);

            if (student == null)
                return null;

            var currentAcademicYear = await _context.AcademicYears
                .AsNoTracking()
                .FirstOrDefaultAsync(y => y.IsCurrent);

            // Tìm niên khóa hiện tại và Enrollment hiện tại
            var currentEnrollment = student.Enrollments
                .OrderByDescending(e => e.ClassRoom?.AcademicYear?.IsCurrent == true ? 1 : 0)
                .ThenByDescending(e => e.EnrolledAt)
                .FirstOrDefault();

            var currentYearId = currentEnrollment?.ClassRoom?.AcademicYearId ?? currentAcademicYear?.Id ?? 0;
            var currentYearName = currentEnrollment?.ClassRoom?.AcademicYear?.Name ?? currentAcademicYear?.Name ?? "Niên khóa hiện hành";

            var dto = new StaffStudent360DetailDto
            {
                ActiveOption = string.IsNullOrWhiteSpace(selectedOption) ? "OVERVIEW" : selectedOption.ToUpperInvariant()
            };

            // 1. Basic Info
            dto.BasicInfo = new StudentBasicInfoDto
            {
                StudentId = student.Id,
                StudentCode = student.StudentCode,
                ChristianName = student.ChristianName,
                FirstName = student.FirstName,
                LastName = student.LastName,
                Gender = student.Gender,
                DateOfBirth = student.DateOfBirth,
                ParentPhone = student.ParentPhone,
                IsActive = student.IsActive,
                CurrentClassName = currentEnrollment?.ClassRoom?.Name,
                CurrentGradeLevel = currentEnrollment?.ClassRoom?.GradeLevel,
                CurrentRoomName = currentEnrollment?.ClassRoom?.RoomName,
                CurrentShift = currentEnrollment?.ClassRoom?.Shift,
                CurrentAcademicYearName = currentYearName,
                CurrentEnrollmentId = currentEnrollment?.Id
            };

            // 2. Attendance & Mass Campaign
            await PopulateAttendanceAndCampaignAsync(dto, student.Id, currentEnrollment);

            // 3. Academic & Past 2 Years (tái sử dụng student.Enrollments đã nạp để tránh 8 SplitQuery thừa)
            await PopulateAcademicHistoryAsync(dto, student.Id, currentYearId, currentEnrollment, student.Enrollments);

            // 4. Sacraments
            await PopulateSacramentsAsync(dto, student);

            // 5. Parent Contact & Templates
            PopulateParentContact(dto, student, currentEnrollment?.ClassRoom?.Name);

            return dto;
        }

        private async Task PopulateAttendanceAndCampaignAsync(
            StaffStudent360DetailDto dto,
            long studentId,
            Enrollment? currentEnrollment)
        {
            var attendanceOverview = new AttendanceOverviewDto();

            if (currentEnrollment != null)
            {
                var attendances = await _context.Attendances
                    .AsNoTracking()
                    .Where(a => a.EnrollmentId == currentEnrollment.Id)
                    .OrderByDescending(a => a.AttendanceDate)
                    .ToListAsync();

                // Lễ Chúa Nhật gần nhất
                var latestSunday = attendances.FirstOrDefault(a => a.DayOfWeek == DayOfWeek.Sunday);
                if (latestSunday != null)
                {
                    attendanceOverview.LatestSunday = MapAttendanceItem(latestSunday, "MASS_SUNDAY");
                }

                // Lễ Thứ Năm gần nhất
                var latestThursday = attendances.FirstOrDefault(a => a.DayOfWeek == DayOfWeek.Thursday);
                if (latestThursday != null)
                {
                    attendanceOverview.LatestThursday = MapAttendanceItem(latestThursday, "MASS_THURSDAY");
                }

                // Giờ học Giáo lý gần nhất
                var latestClass = attendances.FirstOrDefault(a => a.ClassAttended || a.ClassCheckInTime != null || a.ClassStatus != "ABSENT_UNPERMITTED")
                                  ?? attendances.FirstOrDefault();
                if (latestClass != null)
                {
                    attendanceOverview.LatestClassSession = new RecentAttendanceItemDto
                    {
                        AttendanceDate = latestClass.AttendanceDate,
                        IsAttended = latestClass.ClassAttended,
                        Status = latestClass.ClassStatus,
                        StatusDisplay = MapClassStatusDisplay(latestClass.ClassStatus),
                        StatusBadgeColor = MapClassStatusBadge(latestClass.ClassStatus),
                        CheckInTime = latestClass.ClassCheckInTime,
                        SessionType = "CLASS_CATECHISM"
                    };
                }

                // Tổng kết Chuyên cần cả năm
                var massCount = attendances.Count;
                var massAttended = attendances.Count(a => a.AttendedMass);
                attendanceOverview.TotalMassAttendedCurrentYear = massAttended;
                attendanceOverview.TotalMassMissedCurrentYear = massCount - massAttended;
                attendanceOverview.MassAttendanceRatePercent = massCount > 0 ? Math.Round((double)massAttended / massCount * 100, 1) : 100.0;

                var classCount = attendances.Count;
                var classAttended = attendances.Count(a => a.ClassAttended);
                attendanceOverview.TotalClassAttendedCurrentYear = classAttended;
                attendanceOverview.TotalClassMissedCurrentYear = classCount - classAttended;
                attendanceOverview.ClassAttendanceRatePercent = classCount > 0 ? Math.Round((double)classAttended / classCount * 100, 1) : 100.0;
            }

            // Chiến dịch đi lễ 1 tháng
            if (currentEnrollment != null)
            {
                var campaign = await _context.MassCampaigns
                    .AsNoTracking()
                    .Where(c => c.ClassRoomId == currentEnrollment.ClassRoomId && !c.IsDeleted)
                    .OrderByDescending(c => c.CreatedAt)
                    .FirstOrDefaultAsync();

                if (campaign != null)
                {
                    var records = await _context.MassCampaignRecords
                        .AsNoTracking()
                        .Where(r => r.CampaignId == campaign.Id && r.StudentId == studentId)
                        .OrderBy(r => r.AttendanceDate)
                        .ToListAsync();

                    var attendedRecords = records.Where(r => r.Status == "PRESENT" || r.Status == "LATE").ToList();
                    var attendedDays = attendedRecords.Count;

                    // Tính Streak liên tục tính đến ngày gần nhất
                    int streak = 0;
                    var sortedDates = attendedRecords.Select(r => r.AttendanceDate.Date).Distinct().OrderByDescending(d => d).ToList();
                    if (sortedDates.Any())
                    {
                        streak = 1;
                        for (int i = 0; i < sortedDates.Count - 1; i++)
                        {
                            if ((sortedDates[i] - sortedDates[i + 1]).TotalDays == 1)
                            {
                                streak++;
                            }
                            else
                            {
                                break;
                            }
                        }
                    }

                    attendanceOverview.ActiveCampaign = new MassCampaignSummaryDto
                    {
                        CampaignId = campaign.Id,
                        Title = campaign.Title,
                        StartDate = campaign.StartDate,
                        EndDate = campaign.EndDate,
                        TargetDays = campaign.TargetDaysCount,
                        AttendedDays = attendedDays,
                        CurrentStreak = streak,
                        Status = campaign.Status,
                        RecentPresentDatesIso = attendedRecords.OrderByDescending(r => r.AttendanceDate).Take(7).Select(r => r.AttendanceDate.ToString("yyyy-MM-dd")).ToList()
                    };
                }
            }

            dto.Attendance = attendanceOverview;
        }

        private async Task PopulateAcademicHistoryAsync(
            StaffStudent360DetailDto dto,
            long studentId,
            int currentYearId,
            Enrollment? currentEnrollment,
            ICollection<Enrollment>? allStudentEnrollments = null)
        {
            var academicHistory = new AcademicHistoryDto();

            // Điểm số năm hiện tại
            if (currentEnrollment != null && currentEnrollment.GradeRecords.Any())
            {
                var scoreDict = new Dictionary<int, decimal?>();
                var configs = new List<GradeConfiguration>();

                foreach (var gr in currentEnrollment.GradeRecords)
                {
                    if (gr.GradeConfiguration != null)
                    {
                        configs.Add(gr.GradeConfiguration);
                        scoreDict[gr.GradeConfigurationId] = gr.Score;

                        academicHistory.CurrentGrades.Add(new CurrentGradeRecordDto
                        {
                            ColumnName = gr.GradeConfiguration.DisplayName,
                            WeightFactor = gr.GradeConfiguration.WeightFactor,
                            Score = gr.Score,
                            Semester = gr.GradeConfiguration.Semester,
                            Note = gr.Note
                        });
                    }
                }

                // Tính điểm trung bình hiện hành
                academicHistory.CurrentYearAverage = _gradeCalcService.CalculateSemesterAverage(scoreDict, configs);
                if (academicHistory.CurrentYearAverage.HasValue)
                {
                    var avg = academicHistory.CurrentYearAverage.Value;
                    academicHistory.CurrentClassification = avg >= 8.0m ? "Giỏi" : avg >= 6.5m ? "Khá" : avg >= 5.0m ? "Đạt" : "Chưa đạt";
                }
            }

            // Lịch sử 2 Niên khóa liền kề trước đó (1 truy vấn batch thay vì vòng lặp SplitQuery)
            var allYears = _cache != null
                ? await _cache.GetOrSetAsync(
                    CacheKeys.AllAcademicYears,
                    async () => await _context.AcademicYears.AsNoTracking().OrderByDescending(y => y.StartDate).ToListAsync(),
                    TimeSpan.FromHours(6))
                : await _context.AcademicYears.AsNoTracking().OrderByDescending(y => y.StartDate).ToListAsync();

            var pastYears = allYears
                .Where(y => y.Id != currentYearId)
                .Take(2)
                .ToList();

            var pastYearIds = pastYears.Select(y => y.Id).ToList();
            var pastYearHistories = new List<PastYearHistoryDto>(pastYears.Count);

            if (pastYearIds.Count > 0)
            {
                var pastEnrollmentsByYear = (allStudentEnrollments ?? Array.Empty<Enrollment>())
                    .Where(e => e.ClassRoom != null && pastYearIds.Contains(e.ClassRoom.AcademicYearId))
                    .GroupBy(e => e.ClassRoom!.AcademicYearId)
                    .ToDictionary(g => g.Key, g => g.First());

                var pastEnrollmentIds = pastEnrollmentsByYear.Values.Select(e => e.Id).ToList();

                var pastAttStats = pastEnrollmentIds.Count > 0
                    ? await _context.Attendances
                        .AsNoTracking()
                        .Where(a => pastEnrollmentIds.Contains(a.EnrollmentId))
                        .GroupBy(a => a.EnrollmentId)
                        .Select(g => new
                        {
                            EnrollmentId = g.Key,
                            Total = g.Count(),
                            Attended = g.Sum(a => (a.AttendedMass || a.ClassAttended) ? 1 : 0)
                        })
                        .ToDictionaryAsync(x => x.EnrollmentId)
                    : new();

                var historyCodesByYear = (await _context.StudentCodeHistories
                    .AsNoTracking()
                    .Where(h => h.StudentId == studentId && pastYearIds.Contains(h.SourceAcademicYearId))
                    .ToListAsync())
                    .GroupBy(h => h.SourceAcademicYearId)
                    .ToDictionary(g => g.Key, g => g.First());

                foreach (var py in pastYears)
                {
                    pastEnrollmentsByYear.TryGetValue(py.Id, out var pastEnrollment);
                    historyCodesByYear.TryGetValue(py.Id, out var historyCode);

                    if (pastEnrollment != null || historyCode != null)
                    {
                        string className = pastEnrollment?.ClassRoom?.Name ?? historyCode?.SourceClassName ?? "Chưa rõ";
                        string outcome = historyCode?.RolloverOutcome ?? (pastEnrollment?.IsPassed == true ? "PROMOTE" : "RETAIN");

                        decimal? yearAverage = null;
                        if (pastEnrollment != null && pastEnrollment.GradeRecords.Any())
                        {
                            var pScores = pastEnrollment.GradeRecords.ToDictionary(g => g.GradeConfigurationId, g => g.Score);
                            var pConfigs = pastEnrollment.GradeRecords.Where(g => g.GradeConfiguration != null).Select(g => g.GradeConfiguration!).ToList();
                            yearAverage = _gradeCalcService.CalculateSemesterAverage(pScores, pConfigs);
                        }

                        double attendanceRate = 100.0;
                        if (pastEnrollment != null && pastAttStats.TryGetValue(pastEnrollment.Id, out var attStat) && attStat.Total > 0)
                        {
                            attendanceRate = Math.Round((double)attStat.Attended / attStat.Total * 100, 1);
                        }

                        var isPassed = pastEnrollment?.IsPassed ?? (outcome == "PROMOTE" || outcome == "GRADUATE");
                        var classification = yearAverage.HasValue
                            ? (yearAverage.Value >= 8.0m ? "Giỏi" : yearAverage.Value >= 6.5m ? "Khá" : yearAverage.Value >= 5.0m ? "Đạt" : "Yếu")
                            : (isPassed ? "Đạt" : "Chưa đạt");

                        pastYearHistories.Add(new PastYearHistoryDto
                        {
                            AcademicYearId = py.Id,
                            AcademicYearName = py.Name,
                            ClassName = className,
                            YearAverageScore = yearAverage,
                            AttendanceRatePercent = attendanceRate,
                            RolloverOutcome = outcome,
                            RolloverOutcomeDisplay = MapOutcomeDisplay(outcome),
                            IsPassed = isPassed,
                            Classification = classification
                        });
                    }
                }
            }

            academicHistory.PastTwoYears = pastYearHistories;
            dto.Academic = academicHistory;
        }

        private async Task PopulateSacramentsAsync(StaffStudent360DetailDto dto, Student student)
        {
            var sacramentRecords = await _context.StudentSacramentRecords
                .AsNoTracking()
                .Where(r => r.StudentId == student.Id && !r.IsDeleted)
                .ToListAsync();

            var sacramentDto = new SacramentHistoryDto();

            // 1. Rửa Tội
            var baptism = sacramentRecords.FirstOrDefault(r => r.SacramentType == 1);
            if (baptism != null)
            {
                sacramentDto.Baptism = MapSacramentItem("Rửa Tội", baptism);
            }
            else if (student.BaptismDate.HasValue)
            {
                sacramentDto.Baptism = new SacramentMilestoneItemDto
                {
                    MilestoneName = "Rửa Tội",
                    SacramentType = 1,
                    IsReceived = true,
                    ReceivedDate = student.BaptismDate,
                    ParishName = "Giáo xứ Phú Trung"
                };
            }

            // 2. Rước Lễ Lần Đầu
            var firstCommunion = sacramentRecords.FirstOrDefault(r => r.SacramentType == 2);
            if (firstCommunion != null)
            {
                sacramentDto.FirstCommunion = MapSacramentItem("Rước Lễ Lần Đầu", firstCommunion);
            }

            // 3. Thêm Sức
            var confirmation = sacramentRecords.FirstOrDefault(r => r.SacramentType == 3);
            if (confirmation != null)
            {
                sacramentDto.Confirmation = MapSacramentItem("Thêm Sức", confirmation);
            }
            else if (student.ConfirmationDate.HasValue)
            {
                sacramentDto.Confirmation = new SacramentMilestoneItemDto
                {
                    MilestoneName = "Thêm Sức",
                    SacramentType = 3,
                    IsReceived = true,
                    ReceivedDate = student.ConfirmationDate,
                    ParishName = "Giáo xứ Phú Trung"
                };
            }

            // 4. Bao Đồng / Tuyên Hứa Sống Đạo
            var solemn = sacramentRecords.FirstOrDefault(r => r.SacramentType == 4);
            if (solemn != null)
            {
                sacramentDto.SolemnProfession = MapSacramentItem("Bao Đồng", solemn);
            }

            dto.Sacrament = sacramentDto;
        }

        private void PopulateParentContact(StaffStudent360DetailDto dto, Student student, string? className)
        {
            var phone = student.ParentPhone?.Trim();
            var parentDto = new ParentContactDto
            {
                ParentPhone = phone,
                FormattedPhone = FormatPhoneNumber(phone),
                Address = "Giáo xứ Phú Trung, Hạt Tân Sơn Nhì, TGP Sài Gòn"
            };

            var studentFullName = $"{student.FirstName} {student.LastName}".Trim();
            var classDisplay = !string.IsNullOrWhiteSpace(className) ? $"lớp {className}" : "Xứ Đoàn Phú Trung";

            // Tạo các mẫu tin nhắn nhanh gửi phụ huynh qua Zalo / SMS
            parentDto.Templates = new List<ParentMessageQuickTemplateDto>
            {
                new()
                {
                    Title = "Báo vắng điểm danh Chúa Nhật",
                    Category = "ATTENDANCE",
                    Content = $"Kính gửi Quý Phụ huynh, Ban Giáo lý GX Phú Trung xin thông báo: Hôm nay em {studentFullName} ({classDisplay}) vắng Lễ/học Giáo lý. Kính mong Quý Phụ huynh lưu ý nhắc nhở em tham dự đầy đủ."
                },
                new()
                {
                    Title = "Thông báo tiến độ Chiến dịch Đi Lễ",
                    Category = "REMINDER",
                    Content = $"Kính gửi Quý Phụ huynh, em {studentFullName} ({classDisplay}) đang tham gia Chiến dịch Đi Lễ chuẩn bị Bí tích. Kính xin Quý Phụ huynh tiếp tục đồng hành và động viên em duy trì chuỗi tham dự Thánh lễ sốt sắng."
                },
                new()
                {
                    Title = "Nhắc nhở học tập & Kiểm tra Giáo lý",
                    Category = "SACRAMENT",
                    Content = $"Kính gửi Quý Phụ huynh, Ban Giáo lý xin gửi lời chào trân trọng. Sắp tới {classDisplay} sẽ có bài kiểm tra Giáo lý định kỳ. Kính mong Phụ huynh đôn đốc em {studentFullName} ôn bài thật chu đáo."
                },
                new()
                {
                    Title = "Lời khích lệ & Tuyên dương chuyên cần",
                    Category = "ENCOURAGE",
                    Content = $"Ban Giáo lý GX Phú Trung xin chân thành cảm ơn Quý Phụ huynh đã luôn đồng hành cùng em {studentFullName} ({classDisplay}). Em có tinh thần chuyên cần rất tốt trong các sinh hoạt thời gian qua."
                }
            };

            dto.ParentContact = parentDto;
        }

        public async Task RecordLookupLogAsync(long userId, long studentId, string searchTerm, string selectedOption, string? ipAddress)
        {
            try
            {
                _context.StaffQuickLookupLogs.Add(new StaffQuickLookupLog
                {
                    UserId = userId,
                    StudentId = studentId,
                    SearchTerm = searchTerm.Length > 150 ? searchTerm[..150] : searchTerm,
                    SelectedOption = string.IsNullOrWhiteSpace(selectedOption) ? "OVERVIEW" : selectedOption,
                    IpAddress = ipAddress,
                    LookedUpAt = DateTime.UtcNow
                });

                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[StaffStudentLookup] Lỗi khi ghi nhận lịch sử tra cứu của User {UserId}", userId);
            }
        }

        public Task<List<RecentLookupItemDto>> GetRecentLookupsAsync(long userId, int limit = 5)
        {
            return GetRecentLookupsInternalAsync(userId, hasFullAccess: true, authorizedClassIds: null, limit);
        }

        public async Task<List<RecentLookupItemDto>> GetRecentLookupsAsync(long userId, ClaimsPrincipal caller, int limit = 5)
        {
            var (hasFullAccess, authorizedClassIds) = await ResolveCallerScopeAsync(caller);
            return await GetRecentLookupsInternalAsync(userId, hasFullAccess, authorizedClassIds, limit);
        }

        private async Task<List<RecentLookupItemDto>> GetRecentLookupsInternalAsync(
            long userId,
            bool hasFullAccess,
            HashSet<int>? authorizedClassIds,
            int limit)
        {
            if (!hasFullAccess && (authorizedClassIds == null || authorizedClassIds.Count == 0))
            {
                return new List<RecentLookupItemDto>();
            }

            var query = _context.StaffQuickLookupLogs
                .AsNoTracking()
                .Where(l => l.UserId == userId && l.Student != null);

            if (!hasFullAccess)
            {
                query = query.Where(l => l.Student!.Enrollments.Any(e => authorizedClassIds!.Contains(e.ClassRoomId)));
            }

            var logs = await query
                .OrderByDescending(l => l.LookedUpAt)
                .Take(limit * 3)
                .Include(l => l.Student)
                    .ThenInclude(s => s!.Enrollments)
                        .ThenInclude(e => e.ClassRoom)
                .ToListAsync();

            var uniqueStudents = logs
                .Where(l => l.Student != null)
                .GroupBy(l => l.StudentId)
                .Select(g => g.First())
                .Take(limit)
                .ToList();

            var results = new List<RecentLookupItemDto>();
            foreach (var log in uniqueStudents)
            {
                var s = log.Student!;
                var currentClass = s.Enrollments?.OrderByDescending(e => e.EnrolledAt).FirstOrDefault()?.ClassRoom?.Name;
                results.Add(new RecentLookupItemDto
                {
                    StudentId = s.Id,
                    StudentCode = s.StudentCode,
                    ChristianName = s.ChristianName,
                    FullName = $"{s.FirstName} {s.LastName}".Trim(),
                    ClassName = currentClass,
                    LookedUpAt = log.LookedUpAt,
                    TimeAgoDisplay = FormatTimeAgo(log.LookedUpAt)
                });
            }

            return results;
        }

        private static RecentAttendanceItemDto MapAttendanceItem(Attendance a, string sessionType)
        {
            return new RecentAttendanceItemDto
            {
                AttendanceDate = a.AttendanceDate,
                IsAttended = a.AttendedMass,
                Status = a.MassStatus,
                StatusDisplay = MapMassStatusDisplay(a.MassStatus),
                StatusBadgeColor = MapMassStatusBadge(a.MassStatus),
                CheckInTime = a.MassCheckInTime,
                SessionType = sessionType
            };
        }

        private static SacramentMilestoneItemDto MapSacramentItem(string name, StudentSacramentRecord r)
        {
            return new SacramentMilestoneItemDto
            {
                MilestoneName = name,
                SacramentType = r.SacramentType,
                IsReceived = true,
                ReceivedDate = r.ReceivedDate,
                ParishName = r.ParishName,
                PriestName = r.PriestName,
                GodparentName = r.GodparentName,
                RegistryBookNumber = r.RegistryBookNumber,
                Notes = r.Notes
            };
        }

        private static string MapMassStatusDisplay(string status) => status switch
        {
            "PRESENT" => "Có mặt đúng giờ",
            "LATE" => "Đi trễ",
            "ABSENT_PERMITTED" => "Vắng có phép",
            "ABSENT_UNPERMITTED" => "Vắng không phép",
            _ => status
        };

        private static string MapMassStatusBadge(string status) => status switch
        {
            "PRESENT" => "success",
            "LATE" => "warning text-dark",
            "ABSENT_PERMITTED" => "info text-dark",
            "ABSENT_UNPERMITTED" => "danger",
            _ => "secondary"
        };

        private static string MapClassStatusDisplay(string status) => status switch
        {
            "PRESENT" => "Có mặt học giáo lý",
            "LATE" => "Vào lớp trễ",
            "ABSENT_PERMITTED" => "Nghỉ có phép",
            "ABSENT_UNPERMITTED" => "Nghỉ không phép",
            _ => status
        };

        private static string MapClassStatusBadge(string status) => status switch
        {
            "PRESENT" => "success",
            "LATE" => "warning text-dark",
            "ABSENT_PERMITTED" => "info text-dark",
            "ABSENT_UNPERMITTED" => "danger",
            _ => "secondary"
        };

        private static string MapOutcomeDisplay(string outcome) => outcome switch
        {
            "PROMOTE" => "Lên lớp",
            "RETAIN" => "Ở lại lớp",
            "GRADUATE" => "Tốt nghiệp",
            "SKIP" => "Nghỉ học / Chuyển xứ",
            _ => outcome
        };

        private static string FormatPhoneNumber(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return "Chưa cập nhật";
            var clean = new string(phone.Where(char.IsDigit).ToArray());
            if (clean.Length == 10)
            {
                return $"{clean[..4]} {clean.Substring(4, 3)} {clean[7..]}";
            }
            return phone;
        }

        private static string FormatTimeAgo(DateTime utcDate)
        {
            var span = DateTime.UtcNow - utcDate;
            if (span.TotalMinutes < 1) return "Vừa xong";
            if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} phút trước";
            if (span.TotalHours < 24) return $"{(int)span.TotalHours} giờ trước";
            if (span.TotalDays < 7) return $"{(int)span.TotalDays} ngày trước";
            return utcDate.AddHours(7).ToString("dd/MM/yyyy");
        }
    }
}
