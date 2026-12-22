using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ManagerStudentCaltholic.Models.Entities
{
    /// <summary>
    /// Bảng phụ lưu chi tiết từng cột thành phần điểm chuyên cần (CC Đi học, CC Đi lễ CN, Điểm cộng Lễ Thứ 5,
    /// Chuyên cần tổng hợp và thông tin điều chỉnh tay) liên kết trực tiếp qua StudentId theo (Niên khóa, Học kỳ).
    /// </summary>
    [Table("StudentAttendanceScoreDetails")]
    public class StudentAttendanceScoreDetail
    {
        public long Id { get; set; }

        public long StudentId { get; set; }
        public Student Student { get; set; } = null!;

        public long EnrollmentId { get; set; }
        public Enrollment Enrollment { get; set; } = null!;

        public int AcademicYearId { get; set; }
        public AcademicYear AcademicYear { get; set; } = null!;

        public int ClassRoomId { get; set; }
        public ClassRoom ClassRoom { get; set; } = null!;

        [Range(1, 2)]
        public int Semester { get; set; } = 1;

        public long? GradeRecordId { get; set; }
        public GradeRecord? GradeRecord { get; set; }

        [Column(TypeName = "decimal(4,2)")]
        public decimal? ClassAttendanceScore { get; set; }

        [Column(TypeName = "decimal(4,2)")]
        public decimal? SundayMassAttendanceScore { get; set; }

        [Column(TypeName = "decimal(4,2)")]
        public decimal? AttendanceAverageBeforeBonus { get; set; }

        [Column(TypeName = "decimal(4,2)")]
        public decimal ThursdayBonusScore { get; set; }

        [Column(TypeName = "decimal(4,2)")]
        [Range(0.00, 10.00)]
        public decimal FinalAttendanceScore { get; set; }

        public bool SundayMassIncluded { get; set; } = true;

        public bool UnexcusedRemindedOnTime { get; set; }

        public bool IsManualOverride { get; set; }

        [MaxLength(255)]
        public string? ManualNote { get; set; }

        [MaxLength(500)]
        public string? BreakdownSummary { get; set; }

        public long? UpdatedByUserId { get; set; }
        public User? UpdatedByUser { get; set; }

        [MaxLength(100)]
        public string? UpdatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
