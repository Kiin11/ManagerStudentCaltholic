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

    public static class AttendanceFormulaModes
    {
        public const string ParishStandard = "PARISH_STANDARD";
        public const string HybridLegacy = "HYBRID_LEGACY";
    }

    public class ClassExcusedTierDto
    {
        public int MinAbsent { get; set; }
        public int MaxAbsent { get; set; }
        public decimal Score { get; set; } = 10.0m;
    }

    public class ClassUnexcusedTierDto
    {
        public int AbsentCount { get; set; }
        public decimal Score { get; set; } = 8.0m;
        public decimal RemindedScore { get; set; } = 9.0m;
    }

    public class ClassAbsenceRuleDto
    {
        public decimal BaseScore { get; set; } = 10.0m;
        public List<ClassExcusedTierDto> ExcusedTiers { get; set; } = new();
        public decimal ExtraExcusedPenaltyPerSession { get; set; } = 0.0m;
        public List<ClassUnexcusedTierDto> UnexcusedTiers { get; set; } = new();
        public decimal ExtraUnexcusedPenaltyPerSession { get; set; } = 2.0m;
        public decimal LatePenaltyPerSession { get; set; } = 0.0m;
        public int ExcusedAlertThreshold { get; set; } = 9;
        public int UnexcusedParentAlertThreshold { get; set; } = 2;
        public int UnexcusedBoardAlertThreshold { get; set; } = 3;
    }

    public class SundayMassTierDto
    {
        public int MinEffective { get; set; }
        public int MaxEffective { get; set; }
        public decimal Score { get; set; }
    }

    public class SundayMassRuleDto
    {
        public bool IncludeSundayMass { get; set; } = true;
        public string? ExcludeBeforeDate { get; set; } // yyyy-MM-dd (optional, e.g. skip 5 weeks in September)
        public int NonLinedUpDivisor { get; set; } = 2;
        public decimal MinScoreWhenAnyAttended { get; set; } = 1.0m;
        public List<SundayMassTierDto> Tiers { get; set; } = new();
    }

    public class ThursdayBonusRuleDto
    {
        public bool Enabled { get; set; } = true;
        public decimal PointsPerSession { get; set; } = 0.25m;
        public decimal MaxBonusPoints { get; set; } = 2.50m;
        public int GiftMinSessions { get; set; } = 11;
        public string ApplyMode { get; set; } = "ADD_TO_ATTENDANCE_AVG";
    }

    public class ParishStandardAttendanceRuleDto
    {
        public bool AutoExemptLowerKhaiTam { get; set; } = true;
        public ClassAbsenceRuleDto ClassRule { get; set; } = new();
        public SundayMassRuleDto SundayMassRule { get; set; } = new();
        public ThursdayBonusRuleDto ThursdayBonusRule { get; set; } = new();

        public static ParishStandardAttendanceRuleDto Create2026Preset(bool includeSundayMass = true)
        {
            return new ParishStandardAttendanceRuleDto
            {
                AutoExemptLowerKhaiTam = true,
                ClassRule = new ClassAbsenceRuleDto
                {
                    BaseScore = 10.0m,
                    ExcusedTiers = new List<ClassExcusedTierDto>
                    {
                        new() { MinAbsent = 0, MaxAbsent = 2, Score = 10.0m },
                        new() { MinAbsent = 3, MaxAbsent = 3, Score = 9.25m },
                        new() { MinAbsent = 4, MaxAbsent = 4, Score = 8.50m },
                        new() { MinAbsent = 5, MaxAbsent = 5, Score = 7.75m },
                        new() { MinAbsent = 6, MaxAbsent = 6, Score = 7.00m },
                        new() { MinAbsent = 7, MaxAbsent = 7, Score = 6.00m },
                        new() { MinAbsent = 8, MaxAbsent = 8, Score = 5.00m },
                        new() { MinAbsent = 9, MaxAbsent = 9, Score = 4.00m }
                    },
                    ExtraExcusedPenaltyPerSession = 0.0m,
                    UnexcusedTiers = new List<ClassUnexcusedTierDto>
                    {
                        new() { AbsentCount = 1, Score = 8.0m, RemindedScore = 9.0m },
                        new() { AbsentCount = 2, Score = 6.0m, RemindedScore = 7.0m },
                        new() { AbsentCount = 3, Score = 4.0m, RemindedScore = 5.0m }
                    },
                    ExtraUnexcusedPenaltyPerSession = 2.0m,
                    LatePenaltyPerSession = 0.0m,
                    ExcusedAlertThreshold = 9,
                    UnexcusedParentAlertThreshold = 2,
                    UnexcusedBoardAlertThreshold = 3
                },
                SundayMassRule = new SundayMassRuleDto
                {
                    IncludeSundayMass = includeSundayMass,
                    ExcludeBeforeDate = null,
                    NonLinedUpDivisor = 2,
                    MinScoreWhenAnyAttended = 1.0m,
                    Tiers = new List<SundayMassTierDto>
                    {
                        new() { MinEffective = 12, MaxEffective = 999, Score = 10.0m },
                        new() { MinEffective = 11, MaxEffective = 11, Score = 9.0m },
                        new() { MinEffective = 10, MaxEffective = 10, Score = 8.0m },
                        new() { MinEffective = 9, MaxEffective = 9, Score = 7.0m },
                        new() { MinEffective = 8, MaxEffective = 8, Score = 6.0m },
                        new() { MinEffective = 7, MaxEffective = 7, Score = 5.0m },
                        new() { MinEffective = 6, MaxEffective = 6, Score = 4.0m },
                        new() { MinEffective = 5, MaxEffective = 5, Score = 3.0m },
                        new() { MinEffective = 4, MaxEffective = 4, Score = 2.0m },
                        new() { MinEffective = 1, MaxEffective = 3, Score = 1.0m },
                        new() { MinEffective = 0, MaxEffective = 0, Score = 0.0m }
                    }
                },
                ThursdayBonusRule = new ThursdayBonusRuleDto
                {
                    Enabled = true,
                    PointsPerSession = 0.25m,
                    MaxBonusPoints = 2.50m,
                    GiftMinSessions = 11,
                    ApplyMode = "ADD_TO_ATTENDANCE_AVG"
                }
            };
        }
    }

    public class AttendanceHybridFormulaDto
    {
        /// <summary>
        /// Mặc định parameterless = HYBRID_LEGACY để tương thích ngược toàn bộ JSON cũ & unit tests hiện có.
        /// CreateDefault / CreateParishStandard trả về PARISH_STANDARD (Quy ước tính điểm 2026-2027).
        /// </summary>
        public string FormulaMode { get; set; } = AttendanceFormulaModes.HybridLegacy;
        public int AttendanceColumnWeight { get; set; } = 1;
        public decimal BaseScore { get; set; } = 8.0m;
        public decimal MinScore { get; set; } = 0.0m;
        public decimal MaxScore { get; set; } = 10.0m;
        public int RoundingDecimals { get; set; } = 1;
        public ParishStandardAttendanceRuleDto? ParishRule { get; set; }
        public List<AttendanceFormulaCriterionDto> Criteria { get; set; } = new();

        public static AttendanceHybridFormulaDto CreateParishStandard(int weight = 2, bool includeSundayMass = true)
        {
            return new AttendanceHybridFormulaDto
            {
                FormulaMode = AttendanceFormulaModes.ParishStandard,
                AttendanceColumnWeight = Math.Clamp(weight, 1, 5),
                BaseScore = 10.0m,
                MinScore = 0.0m,
                MaxScore = 10.0m,
                RoundingDecimals = 2,
                ParishRule = ParishStandardAttendanceRuleDto.Create2026Preset(includeSundayMass),
                Criteria = new List<AttendanceFormulaCriterionDto>()
            };
        }

        public static AttendanceHybridFormulaDto CreateDefault(int weight = 2, bool includeSundayMass = true)
            => CreateParishStandard(weight, includeSundayMass);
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
        public bool SundayClassUnexcusedRemindedOnTime { get; set; }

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
        public decimal? ClassAttendanceScore { get; set; }
        public decimal? SundayMassAttendanceScore { get; set; }
        public decimal? AttendanceAverageBeforeBonus { get; set; }
        public decimal ThursdayBonusScore { get; set; }
        public bool SundayMassIncluded { get; set; } = true;
        public int EffectiveSundayMassSessions { get; set; }
        public bool EligibleForThursdayGift { get; set; }
        public bool WasClampedToZero { get; set; }
        public bool WasClampedToMax { get; set; }
        public string Breakdown { get; set; } = string.Empty;
        public List<string> Warnings { get; set; } = new();
        public List<string> DisciplineAlerts { get; set; } = new();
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
        public decimal? ClassAttendanceScore { get; set; }
        public decimal? SundayMassAttendanceScore { get; set; }
        public decimal? AttendanceAverageBeforeBonus { get; set; }
        public decimal ThursdayBonusScore { get; set; }
        public bool SundayMassIncluded { get; set; } = true;
        public bool UnexcusedRemindedOnTime { get; set; }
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

    public class AttendanceFormulaSourceInfoDto
    {
        public string ScopeType { get; set; } = "DEFAULT"; // PARISH_SAMPLE | CLASS_CUSTOM | DEFAULT
        public string ScopeLabel { get; set; } = "Mặc định hệ thống (Quy ước 2026–2027)";
        public bool IsClassCustom { get; set; }
        public bool HasParishSample { get; set; }
        public long? ReferencePdfFileId { get; set; }
        public string? ReferencePdfFileName { get; set; }
        public string? ReferencePdfUrl { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
        public bool CanManageParishSample { get; set; }
        public bool CanCustomizeClassFormula { get; set; }
        public bool IsSundayMassExemptDefault { get; set; }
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
        public bool CanManageParishSample { get; set; }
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
        public bool CanManageParishSample { get; set; }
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

        // Bước 2: Công thức kết hợp & Nguồn mẫu chuẩn (FEAT-ATT-SAMPLE)
        public AttendanceHybridFormulaDto Formula { get; set; } = new();
        public AttendanceFormulaSourceInfoDto FormulaSource { get; set; } = new();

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
        public decimal? ExistingDbClassScore { get; set; }
        public decimal? ExistingDbSundayMassScore { get; set; }
        public decimal? ExistingDbThursdayBonusScore { get; set; }
        public bool ExistingDbIsManualOverride { get; set; }
        public string? ExistingDbManualNote { get; set; }
        public bool ExistingDbUnexcusedRemindedOnTime { get; set; }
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

        [Range(0.0, 10.0)]
        public decimal? ClassAttendanceScore { get; set; }

        [Range(0.0, 10.0)]
        public decimal? SundayMassAttendanceScore { get; set; }

        [Range(0.0, 10.0)]
        public decimal? AttendanceAverageBeforeBonus { get; set; }

        [Range(0.0, 5.0)]
        public decimal ThursdayBonusScore { get; set; }

        public bool SundayMassIncluded { get; set; } = true;

        public bool UnexcusedRemindedOnTime { get; set; }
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

    public class ParishSampleConfigResponseDto
    {
        public int AcademicYearId { get; set; }
        public int Semester { get; set; }
        public bool Exists { get; set; }
        public AttendanceHybridFormulaDto Formula { get; set; } = new();
        public long? ReferencePdfFileId { get; set; }
        public string? ReferencePdfFileName { get; set; }
        public string? ReferencePdfUrl { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
    }

    public class SaveParishAttendanceSampleFormDto
    {
        [Range(1, 2)]
        public int Semester { get; set; } = 1;

        [Required]
        public string FormulaJson { get; set; } = string.Empty;

        public IFormFile? ReferencePdfFile { get; set; }
    }

    public class SaveClassCustomFormulaRequestDto
    {
        [Range(1, int.MaxValue)]
        public int ClassId { get; set; }

        [Range(1, 2)]
        public int Semester { get; set; } = 1;

        [Required]
        public AttendanceHybridFormulaDto Formula { get; set; } = new();
    }

    public class ResetClassFormulaRequestDto
    {
        [Range(1, int.MaxValue)]
        public int ClassId { get; set; }

        [Range(1, 2)]
        public int Semester { get; set; } = 1;
    }
}
