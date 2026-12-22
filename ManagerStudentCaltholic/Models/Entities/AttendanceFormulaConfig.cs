using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ManagerStudentCaltholic.Models.Entities
{
    public static class AttendanceFormulaScopeType
    {
        public const string ParishSample = "PARISH_SAMPLE";
        public const string ClassCustom = "CLASS_CUSTOM";
    }

    /// <summary>
    /// FEAT-ATT-SAMPLE (TASK-ATT-08): Cấu hình công thức chấm điểm chuyên cần 2 tầng:
    /// - PARISH_SAMPLE (ClassId = NULL): Mẫu chuẩn toàn Giáo xứ theo (AcademicYearId, Semester), kèm PDF quy định trên CloudMediaFiles.
    /// - CLASS_CUSTOM (ClassId != NULL): Bản tùy chỉnh riêng cho từng lớp do GLV Chủ nhiệm (RoleInClass = 'HEAD') thiết lập.
    /// </summary>
    [Table("AttendanceFormulaConfigs")]
    public class AttendanceFormulaConfig
    {
        public long Id { get; set; }

        public int AcademicYearId { get; set; }
        public AcademicYear AcademicYear { get; set; } = null!;

        [Range(1, 2)]
        public int Semester { get; set; } = 1;

        public int? ClassId { get; set; }
        public ClassRoom? ClassRoom { get; set; }

        [Required, MaxLength(20)]
        public string ScopeType { get; set; } = AttendanceFormulaScopeType.ParishSample;

        [Required]
        [Column(TypeName = "jsonb")]
        public string FormulaJson { get; set; } = "{}";

        public long? ReferencePdfFileId { get; set; }
        public CloudMediaFile? ReferencePdfFile { get; set; }

        public long? UpdatedByUserId { get; set; }
        public User? UpdatedByUser { get; set; }

        [MaxLength(100)]
        public string? UpdatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
