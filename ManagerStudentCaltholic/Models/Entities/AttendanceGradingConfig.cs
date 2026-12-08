using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ManagerStudentCaltholic.Models.Entities
{
    /// <summary>
    /// FEAT-P6-02 (TASK-ATT-03): Lưu khung thời gian (FromDate - ToDate theo UTC+7) và cấu hình công thức
    /// tính điểm Chuyên cần kết hợp mặc định theo từng lớp & học kỳ.
    /// </summary>
    [Table("AttendanceGradingConfigs")]
    public class AttendanceGradingConfig
    {
        public long Id { get; set; }

        public int AcademicYearId { get; set; }
        public AcademicYear AcademicYear { get; set; } = null!;

        public int ClassRoomId { get; set; }
        public ClassRoom ClassRoom { get; set; } = null!;

        [Range(1, 2)]
        public int Semester { get; set; } = 1;

        [Column(TypeName = "date")]
        public DateTime FromDate { get; set; }

        [Column(TypeName = "date")]
        public DateTime ToDate { get; set; }

        [Required]
        [Column(TypeName = "jsonb")]
        public string FormulaJson { get; set; } = "{}";

        public long? UpdatedByUserId { get; set; }
        public User? UpdatedByUser { get; set; }

        [MaxLength(100)]
        public string? UpdatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
