using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ManagerStudentCaltholic.Models.Entities
{
    /// <summary>
    /// FEAT-P6-02 (TASK-ATT-07): Nhật ký kiểm toán mỗi lần chốt lưu điểm Chuyên cần vào Sổ điểm.
    /// </summary>
    [Table("AttendanceScoreAuditLogs")]
    public class GradeAuditLog
    {
        public long Id { get; set; }

        public long? GradeRecordId { get; set; }
        public GradeRecord? GradeRecord { get; set; }

        public long EnrollmentId { get; set; }
        public Enrollment Enrollment { get; set; } = null!;

        public int GradeConfigurationId { get; set; }
        public GradeConfiguration GradeConfiguration { get; set; } = null!;

        [Column(TypeName = "decimal(4,2)")]
        public decimal? OldScore { get; set; }

        [Column(TypeName = "decimal(4,2)")]
        public decimal? SuggestedScore { get; set; }

        [Column(TypeName = "decimal(4,2)")]
        [Range(0.00, 10.00)]
        public decimal FinalScore { get; set; }

        public bool IsManualOverride { get; set; }

        [MaxLength(255)]
        public string? ManualNote { get; set; }

        [MaxLength(500)]
        public string? BreakdownSummary { get; set; }

        [Column(TypeName = "jsonb")]
        public string? FormulaSnapshotJson { get; set; }

        [Required, MaxLength(40)]
        public string ActionSource { get; set; } = "STEP5_REAL";

        public long? UpdatedByUserId { get; set; }
        public User? UpdatedByUser { get; set; }

        [Required, MaxLength(100)]
        public string UpdatedBy { get; set; } = "SYSTEM";

        [MaxLength(45)]
        public string? IpAddress { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
