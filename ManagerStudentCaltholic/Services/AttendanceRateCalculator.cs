using ManagerStudentCaltholic.Models.Entities;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// INV-G6 FIX: Nguồn tính toán tỷ lệ chuyên cần duy nhất (Single Source of Truth) dùng chung cho
    /// ClassEvaluationService, SacramentEvaluationService và PromotionEvaluationService.
    ///
    /// Quy chuẩn thống nhất:
    /// - Mẫu số theo buổi Lễ Chúa Nhật và Giờ Học của cả lớp (chống chia 0 / NaN khi lớp chưa có buổi Chúa Nhật).
    /// - Trọng số: Có mặt / Xếp hàng = 1.0 | Đi trễ = 0.8 | Nghỉ có phép = 0.5 | Nghỉ không phép = 0.0.
    /// - Tỷ lệ tổng hợp = làm tròn 1 chữ số thập phân của (MassRate + ClassRate) / 2.
    /// </summary>
    public static class AttendanceRateCalculator
    {
        public static (int SunMassDays, int ClassDays) ComputeClassSessionTotals(IEnumerable<Attendance> classAttendances)
        {
            var sunDates = new HashSet<DateTime>();
            var clsDates = new HashSet<DateTime>();

            foreach (var a in classAttendances)
            {
                if (a.DayOfWeek == DayOfWeek.Sunday &&
                    (a.AttendedMass || a.MassStatus != AttendanceStatus.AbsentUnpermitted))
                {
                    sunDates.Add(a.AttendanceDate.Date);
                }

                if (a.ClassAttended ||
                    (a.DayOfWeek == DayOfWeek.Sunday && a.ClassStatus != AttendanceStatus.AbsentUnpermitted))
                {
                    clsDates.Add(a.AttendanceDate.Date);
                }
            }

            return (sunDates.Count, clsDates.Count);
        }

        public static (double MassRate, double ClassRate, double CombinedRate) ComputeStudentRates(
            IEnumerable<Attendance> studentAttendances,
            int classSunMassDays,
            int classClassDays)
        {
            double massPoints = 0.0;
            double classPoints = 0.0;
            int studentSundayCount = 0;

            foreach (var a in studentAttendances)
            {
                if (a.DayOfWeek == DayOfWeek.Sunday)
                {
                    studentSundayCount++;
                    if (a.AttendedMass)
                    {
                        if (a.MassStatus == AttendanceStatus.Present || a.MassStatus == AttendanceStatus.LinedUp)
                            massPoints += 1.0;
                        else if (a.MassStatus == AttendanceStatus.Late)
                            massPoints += 0.8;
                    }
                    else if (a.MassStatus == AttendanceStatus.AbsentPermitted)
                    {
                        massPoints += 0.5;
                    }
                }

                if (a.ClassAttended)
                {
                    if (a.ClassStatus == AttendanceStatus.Present || a.ClassStatus == AttendanceStatus.LinedUp)
                        classPoints += 1.0;
                    else if (a.ClassStatus == AttendanceStatus.Late)
                        classPoints += 0.8;
                }
                else if (a.DayOfWeek == DayOfWeek.Sunday && a.ClassStatus == AttendanceStatus.AbsentPermitted)
                {
                    classPoints += 0.5;
                }
            }

            int massDenominator = classSunMassDays > 0 ? classSunMassDays : studentSundayCount;
            int classDenominator = classClassDays > 0 ? classClassDays : studentSundayCount;

            double massRate = massDenominator > 0
                ? Math.Min(100.0, Math.Round((massPoints / massDenominator) * 100.0, 1))
                : 100.0;

            double classRate = classDenominator > 0
                ? Math.Min(100.0, Math.Round((classPoints / classDenominator) * 100.0, 1))
                : 100.0;

            double combinedRate = Math.Round((massRate + classRate) / 2.0, 1);
            return (massRate, classRate, combinedRate);
        }
    }
}
