using System.ComponentModel.DataAnnotations;

namespace ManagerStudentCaltholic.Models.DTOs
{
    public static class AttendanceFormulaOperators
    {
        public const string EqualsOp = "EQUALS";
        public const string BetweenOp = "BETWEEN";
        public const string GreaterThanOp = "GREATER_THAN";
        public const string LessThanOp = "LESS_THAN";
    }

    public static class AttendanceFormulaMatchModes
    {
        public const string BestSingleMatch = "BEST_SINGLE_MATCH";
        public const string FirstMatch = "FIRST_MATCH";
        public const string SumAllMatched = "SUM_ALL_MATCHED";
    }

    public static class AttendanceFormulaOperations
    {
        public const string Add = "ADD";
        public const string Subtract = "SUBTRACT";
    }

    public class AttendanceHybridFormulaDto
    {
        public int AttendanceColumnWeight { get; set; } = 1;
        public decimal BaseScore { get; set; } = 8.0m;
        public decimal MinScore { get; set; } = 0.0m;
        public decimal MaxScore { get; set; } = 10.0m;
        public int RoundingDecimals { get; set; } = 1;
        public List<AttendanceFormulaCriterionDto> Criteria { get; set; } = new();

        public static AttendanceHybridFormulaDto CreateDefault(int weight = 1)
        {
            return new AttendanceHybridFormulaDto
            {
                AttendanceColumnWeight = Math.Clamp(weight, 1, 5),
                BaseScore = 10.0m,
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
                            new() { Enabled = true, TargetStatus = "PRESENT", Operation = AttendanceFormulaOperations.Add, PointsPerSession = 0.1m }
                        },
                        ConditionalRules = new AttendanceConditionalRuleGroupDto
                        {
                            Enabled = false,
                            TargetStatus = "PRESENT",
                            MatchMode = AttendanceFormulaMatchModes.BestSingleMatch,
                            Conditions = new List<AttendanceConditionItemDto>
                            {
                                new() { Operator = AttendanceFormulaOperators.BetweenOp, MinValue = 1, MaxValue = 3, Operation = AttendanceFormulaOperations.Add, Points = 0.25m },
                                new() { Operator = AttendanceFormulaOperators.BetweenOp, MinValue = 4, MaxValue = 6, Operation = AttendanceFormulaOperations.Add, Points = 0.5m },
                                new() { Operator = AttendanceFormulaOperators.GreaterThanOp, Value = 6, Operation = AttendanceFormulaOperations.Add, Points = 1.0m }
                            }
                        }
                    },
                    new()
                    {
                        Id = "sunday_class",
                        Label = "Học Giáo lý Chúa Nhật",
                        Enabled = true,
                        PerSessionRules = new List<AttendancePerSessionRuleDto>
                        {
                            new() { Enabled = true, TargetStatus = "ABSENT_UNEXCUSED", Operation = AttendanceFormulaOperations.Subtract, PointsPerSession = 0.5m },
                            new() { Enabled = true, TargetStatus = "LATE", Operation = AttendanceFormulaOperations.Subtract, PointsPerSession = 0.2m }
                        },
                        ConditionalRules = new AttendanceConditionalRuleGroupDto
                        {
                            Enabled = false,
                            TargetStatus = "ABSENT_UNEXCUSED",
                            MatchMode = AttendanceFormulaMatchModes.BestSingleMatch,
                            Conditions = new List<AttendanceConditionItemDto>
                            {
                                new() { Operator = AttendanceFormulaOperators.EqualsOp, Value = 0, Operation = AttendanceFormulaOperations.Add, Points = 0.5m },
                                new() { Operator = AttendanceFormulaOperators.GreaterThanOp, Value = 3, Operation = AttendanceFormulaOperations.Subtract, Points = 1.0m }
                            }
                        }
                    },
                    new()
                    {
                        Id = "sunday_mass",
                        Label = "Đi lễ Chúa Nhật",
                        Enabled = true,
                        PerSessionRules = new List<AttendancePerSessionRuleDto>
                        {
                            new() { Enabled = true, TargetStatus = "ABSENT_UNEXCUSED", Operation = AttendanceFormulaOperations.Subtract, PointsPerSession = 0.5m },
                            new() { Enabled = true, TargetStatus = "LATE", Operation = AttendanceFormulaOperations.Subtract, PointsPerSession = 0.2m }
                        },
                        ConditionalRules = new AttendanceConditionalRuleGroupDto
                        {
                            Enabled = false,
                            TargetStatus = "PRESENT",
                            MatchMode = AttendanceFormulaMatchModes.BestSingleMatch,
                            Conditions = new List<AttendanceConditionItemDto>
                            {
                                new() { Operator = AttendanceFormulaOperators.BetweenOp, MinValue = 1, MaxValue = 3, Operation = AttendanceFormulaOperations.Add, Points = 0.3m },
                                new() { Operator = AttendanceFormulaOperators.BetweenOp, MinValue = 4, MaxValue = 6, Operation = AttendanceFormulaOperations.Add, Points = 0.6m },
                                new() { Operator = AttendanceFormulaOperators.GreaterThanOp, Value = 6, Operation = AttendanceFormulaOperations.Add, Points = 1.0m }
                            }
                        }
                    }
                }
            };
        }
    }

    public class AttendanceFormulaCriterionDto
    {
        public string Id { get; set; } = string.Empty; // thursday_mass | sunday_class | sunday_mass
        public string Label { get; set; } = string.Empty;
        public bool Enabled { get; set; } = true;
        public List<AttendancePerSessionRuleDto> PerSessionRules { get; set; } = new();
        public AttendanceConditionalRuleGroupDto ConditionalRules { get; set; } = new();
    }

    public class AttendancePerSessionRuleDto
    {
        public bool Enabled { get; set; } = true;
        public string TargetStatus { get; set; } = "PRESENT"; // PRESENT | LATE | ABSENT_EXCUSED | ABSENT_UNEXCUSED
        public string Operation { get; set; } = AttendanceFormulaOperations.Add; // ADD | SUBTRACT
        public decimal PointsPerSession { get; set; } = 0.1m;
    }

    public class AttendanceConditionalRuleGroupDto
    {
        public bool Enabled { get; set; }
        public string TargetStatus { get; set; } = "PRESENT";
        public string MatchMode { get; set; } = AttendanceFormulaMatchModes.BestSingleMatch;
        public List<AttendanceConditionItemDto> Conditions { get; set; } = new();
    }

    public class AttendanceConditionItemDto
    {
        public string Operator { get; set; } = AttendanceFormulaOperators.EqualsOp; // EQUALS | BETWEEN | GREATER_THAN | LESS_THAN
        public int? Value { get; set; }
        public int? MinValue { get; set; }
        public int? MaxValue { get; set; }
        public string Operation { get; set; } = AttendanceFormulaOperations.Add; // ADD | SUBTRACT
        public decimal Points { get; set; } = 0.5m;
    }

    public class StudentAttendanceCountersDto
    {
        // Đi lễ Thứ 5
        public int ThursdayMassPresent { get; set; }
        public int ThursdayMassAbsent { get; set; }

        // Học Giáo lý Chúa Nhật
        public int SundayClassPresent { get; set; }
        public int SundayClassLate { get; set; }
        public int SundayClassAbsentExcused { get; set; }
        public int SundayClassAbsentUnexcused { get; set; }

        // Đi lễ Chúa Nhật
        public int SundayMassLinedUp { get; set; }
        public int SundayMassPresent { get; set; }
        public int SundayMassLate { get; set; }
        public int SundayMassAbsentExcused { get; set; }
        public int SundayMassAbsentUnexcused { get; set; }
    }

    public class AttendanceScoreCalculationResultDto
    {
        public decimal RawScore { get; set; }
        public decimal SuggestedScore { get; set; }
        public bool WasClampedToZero { get; set; }
        public bool WasClampedToMax { get; set; }
        public string Breakdown { get; set; } = string.Empty;
        public List<string> Warnings { get; set; } = new();
    }

    public class RedisAttendanceReviewItemDto
    {
        public int AcademicYearId { get; set; }
        public string Semester { get; set; } = "HK1";
        public int ClassId { get; set; }
        public long UserId { get; set; }
        public long StudentId { get; set; }
        public long EnrollmentId { get; set; }
        public string StudentCode { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public int AttendanceColumnWeight { get; set; } = 1;
        public bool IsAssumedWeight { get; set; }
        public decimal SuggestedScore { get; set; }
        public decimal FinalDryRunScore { get; set; }
        public bool IsManualOverride { get; set; }
        public string? ManualNote { get; set; }
        public string Breakdown { get; set; } = string.Empty;
        public decimal? TempSemesterAverage { get; set; }
        public string TempRank { get; set; } = "Chưa đủ điểm";
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class RedisDryRunMetaDto
    {
        public int AcademicYearId { get; set; }
        public string Semester { get; set; } = "HK1";
        public int ClassId { get; set; }
        public long UserId { get; set; }
        public int AssumedAttendanceWeight { get; set; } = 1;
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }
        public AttendanceHybridFormulaDto? Formula { get; set; }
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class AttendanceReviewClassOptionDto
    {
        public int ClassId { get; set; }
        public string ClassName { get; set; } = string.Empty;
        public string GradeLevel { get; set; } = string.Empty;
        public bool IsGradeLocked { get; set; }
    }

    public class AttendanceReviewPageViewModel
    {
        public int AcademicYearId { get; set; }
        public string AcademicYearName { get; set; } = string.Empty;
        public int SelectedClassId { get; set; }
        public string SelectedClassName { get; set; } = string.Empty;
        public string SelectedGradeLevel { get; set; } = string.Empty;
        public int SelectedSemester { get; set; } = 1;
        public bool IsAdmin { get; set; }
        public bool IsHomeroomTeacher { get; set; }
        public bool IsGradeLocked { get; set; }
        public bool ForceDryRunOnly { get; set; }
        public bool InitialDryRunMode { get; set; }
        public string CurrentUserFullName { get; set; } = string.Empty;
        public string CurrentUserRoleLabel { get; set; } = string.Empty;
        public List<AttendanceReviewClassOptionDto> AllowedClasses { get; set; } = new();
    }

    public class AttendanceReviewInitResponseDto
    {
        public int AcademicYearId { get; set; }
        public string AcademicYearName { get; set; } = string.Empty;
        public int ClassId { get; set; }
        public string ClassName { get; set; } = string.Empty;
        public string GradeLevel { get; set; } = string.Empty;
        public int Semester { get; set; }
        public bool IsAdmin { get; set; }
        public bool IsGradeLocked { get; set; }
        public bool CanSaveRealToDb { get; set; }
        public bool IsDryRun { get; set; }

        // Pre-check Hệ số cột Chuyên cần
        public bool HasAttendanceColumnInDb { get; set; }
        public int? AttendanceColumnId { get; set; }
        public string AttendanceColumnName { get; set; } = "Chuyên cần";
        public int? AttendanceColumnWeight { get; set; }
        public bool IsAssumedWeight { get; set; }
        public bool RequiresWeightSetup { get; set; }

        // Bước 1: Khung thời gian
        public bool HasSavedTimeWindow { get; set; }
        public string FromDate { get; set; } = string.Empty; // yyyy-MM-dd
        public string ToDate { get; set; } = string.Empty;   // yyyy-MM-dd

        // Bước 2: Công thức kết hợp
        public AttendanceHybridFormulaDto Formula { get; set; } = new();

        // Bước 5: Danh sách đang lưu tạm trên Redis (TTL 12h)
        public List<RedisAttendanceReviewItemDto> ReviewQueue { get; set; } = new();
        public int RedisTtlHours { get; set; } = 12;
    }

    public class EnsureAttendanceColumnRequestDto
    {
        [Range(1, int.MaxValue)]
        public int ClassId { get; set; }

        [Range(1, 2)]
        public int Semester { get; set; } = 1;

        [Range(1, 5)]
        public int WeightFactor { get; set; } = 1;

        public bool IsDryRun { get; set; }
    }

    public class SaveTimeWindowAndFormulaRequestDto
    {
        [Range(1, int.MaxValue)]
        public int ClassId { get; set; }

        [Range(1, 2)]
        public int Semester { get; set; } = 1;

        [Required]
        public DateTime FromDate { get; set; }

        [Required]
        public DateTime ToDate { get; set; }

        public AttendanceHybridFormulaDto? Formula { get; set; }

        public bool IsDryRun { get; set; }
    }

    public class StudentComponentScoreItemDto
    {
        public int GradeConfigurationId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string ScoreType { get; set; } = string.Empty;
        public int WeightFactor { get; set; }
        public decimal? Score { get; set; }
    }

    public class AttendanceStudentStatsItemDto
    {
        public long StudentId { get; set; }
        public long EnrollmentId { get; set; }
        public string StudentCode { get; set; } = string.Empty;
        public List<string> HistoricalCodes { get; set; } = new();
        public string ChristianName { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public decimal? ExistingDbAttendanceScore { get; set; }
        public bool HasExistingDbScore { get; set; }
        public bool IsInReviewQueue { get; set; }
        public StudentAttendanceCountersDto Stats { get; set; } = new();
        public List<StudentComponentScoreItemDto> OtherScores { get; set; } = new();
        public double CombinedAttendanceRate { get; set; } = 100.0;
    }

    public class AttendanceStudentsQueryResponseDto
    {
        public int TotalClassStudents { get; set; }
        public int MissingAttendanceCount { get; set; }
        public int InQueueCount { get; set; }
        public List<AttendanceStudentStatsItemDto> Students { get; set; } = new();
    }

    public class SaveReviewItemToRedisRequestDto
    {
        [Range(1, int.MaxValue)]
        public int ClassId { get; set; }

        [Range(1, 2)]
        public int Semester { get; set; } = 1;

        [Range(1, long.MaxValue)]
        public long StudentId { get; set; }

        [Range(1, long.MaxValue)]
        public long EnrollmentId { get; set; }

        public bool IsDryRun { get; set; }

        [Range(0.0, 10.0)]
        public decimal SuggestedScore { get; set; }

        [Range(0.0, 10.0)]
        public decimal FinalScore { get; set; }

        public bool IsManualOverride { get; set; }

        [MaxLength(255)]
        public string? ManualNote { get; set; }

        [MaxLength(500)]
        public string? Breakdown { get; set; }

        [Range(1, 5)]
        public int AttendanceColumnWeight { get; set; } = 1;

        public bool IsAssumedWeight { get; set; }
    }

    public class BatchDryRunToRedisRequestDto
    {
        [Range(1, int.MaxValue)]
        public int ClassId { get; set; }

        [Range(1, 2)]
        public int Semester { get; set; } = 1;

        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public AttendanceHybridFormulaDto Formula { get; set; } = new();
        public bool OnlyMissingStudents { get; set; } = true;
        public bool IsDryRun { get; set; } = true;
        public int AttendanceColumnWeight { get; set; } = 1;
        public bool IsAssumedWeight { get; set; }
    }

    public class RemoveReviewItemRequestDto
    {
        [Range(1, int.MaxValue)]
        public int ClassId { get; set; }

        [Range(1, 2)]
        public int Semester { get; set; } = 1;

        [Range(1, long.MaxValue)]
        public long StudentId { get; set; }

        public bool IsDryRun { get; set; }
    }

    public class EndDryRunRequestDto
    {
        [Range(1, int.MaxValue)]
        public int ClassId { get; set; }

        [Range(1, 2)]
        public int Semester { get; set; } = 1;
    }

    public class CommitAttendanceScoresRequestDto
    {
        [Range(1, int.MaxValue)]
        public int ClassId { get; set; }

        [Range(1, 2)]
        public int Semester { get; set; } = 1;

        public bool FromDryRun { get; set; }
        public AttendanceHybridFormulaDto? FormulaSnapshot { get; set; }
    }
}
