using System.Text.Json;
using ManagerStudentCaltholic.Interface.Services;
using ManagerStudentCaltholic.Models.Entities;
using NCalc;

namespace ManagerStudentCaltholic.Services
{
    public class GradeCalculationService : IGradeCalculationService
    {
        public decimal CalculateAttendanceScore(
            int absentMassUnexcused, int absentMassExcused, int lateMass,
            int absentClassUnexcused, int absentClassExcused, int lateClass,
            AttendanceScoreRule rule)
        {
            var totalPenalty = (absentMassUnexcused * rule.PenaltyMassUnexcused)
                             + (absentMassExcused * rule.PenaltyMassExcused)
                             + (lateMass * rule.PenaltyMassLate)
                             + (absentClassUnexcused * rule.PenaltyClassUnexcused)
                             + (absentClassExcused * rule.PenaltyClassExcused)
                             + (lateClass * rule.PenaltyClassLate);

            var finalScore = rule.BaseScore - totalPenalty;
            return Math.Round(Math.Max(rule.MinScore, finalScore), 2);
        }

        // 1. Tính ĐTB Học Kỳ: Tổng(Điểm * Hệ số) / Tổng Hệ số
        public decimal? CalculateSemesterAverage(Dictionary<int, decimal?> scores, List<GradeConfiguration> configs)
            => CalculateSemesterAverage(scores, configs, requireAttendanceColumn: false);

        public decimal? CalculateSemesterAverage(
            Dictionary<int, decimal?> scores,
            List<GradeConfiguration> configs,
            bool requireAttendanceColumn)
        {
            if (scores == null || configs == null || configs.Count == 0) return null;

            // FEAT-P6-02 (Patch #7): Zero-allocation single-pass check (tránh cấp phát List<GradeConfiguration> cho mỗi học sinh)
            bool hasAnyAttendanceCol = false;
            bool hasAttendanceScore = false;
            decimal totalWeightedScore = 0;
            int totalWeight = 0;
            int countValid = 0;

            for (int i = 0; i < configs.Count; i++)
            {
                var col = configs[i];
                if (col.WeightFactor < 0)
                    return null;

                bool hasScore = scores.TryGetValue(col.Id, out var score) && score.HasValue;

                if (string.Equals(col.ScoreType, GradeConfiguration.ScoreTypeAttendance, StringComparison.OrdinalIgnoreCase))
                {
                    // INV-G2 FIX: Chỉ tính cột Chuyên cần có WeightFactor > 0 để tránh cột trọng số 0
                    // vượt qua requireAttendanceColumn=true mà không đóng góp vào ĐTB.
                    if (col.WeightFactor > 0)
                    {
                        hasAnyAttendanceCol = true;
                        if (hasScore) hasAttendanceScore = true;
                    }
                }

                if (hasScore && col.WeightFactor > 0)
                {
                    totalWeightedScore += score!.Value * col.WeightFactor;
                    totalWeight += col.WeightFactor;
                    countValid++;
                }
            }

            if (requireAttendanceColumn && !hasAnyAttendanceCol) return null;
            if (hasAnyAttendanceCol && !hasAttendanceScore) return null;
            if (totalWeight <= 0 || countValid == 0) return null;

            return Math.Round(totalWeightedScore / totalWeight, 2, MidpointRounding.AwayFromZero);
        }

        public bool HasAttendanceScorePresent(Dictionary<int, decimal?> scores, List<GradeConfiguration> configs)
        {
            if (scores == null || configs == null || configs.Count == 0) return false;
            for (int i = 0; i < configs.Count; i++)
            {
                var col = configs[i];
                if (string.Equals(col.ScoreType, GradeConfiguration.ScoreTypeAttendance, StringComparison.OrdinalIgnoreCase) &&
                    scores.TryGetValue(col.Id, out var sc) && sc.HasValue)
                {
                    return true;
                }
            }
            return false;
        }

        // 2. Tính ĐTB Cả Năm: (ĐTB_HK1 * 1 + ĐTB_HK2 * 2) / 3 (hoặc theo hệ số cấu hình)
        public decimal? CalculateYearAverage(decimal? hk1Average, decimal? hk2Average, int hk1Weight = 1, int hk2Weight = 2)
        {
            if (hk1Weight < 0 || hk2Weight < 0 || (hk1Weight + hk2Weight) <= 0) return null;

            if (!hk1Average.HasValue && !hk2Average.HasValue) return null;
            if (hk1Average.HasValue && !hk2Average.HasValue) return hk1Average;
            if (!hk1Average.HasValue && hk2Average.HasValue) return hk2Average;

            var totalWeighted = (hk1Average!.Value * hk1Weight) + (hk2Average!.Value * hk2Weight);
            return Math.Round(totalWeighted / (hk1Weight + hk2Weight), 2, MidpointRounding.AwayFromZero);
        }

        // 3. Xếp loại dựa trên cấu hình ngưỡng JSON
        public string DetermineClassification(decimal average, string evaluationRulesJson)
        {
            try
            {
                var thresholds = JsonSerializer.Deserialize<Dictionary<string, decimal>>(evaluationRulesJson);
                if (thresholds == null) return "Chưa xếp loại";

                if (thresholds.TryGetValue("Gioi", out var g) && average >= g) return "Giỏi";
                if (thresholds.TryGetValue("Kha", out var k) && average >= k) return "Khá";
                if (thresholds.TryGetValue("Dat", out var d) && average >= d) return "Đạt";
                return "Yếu";
            }
            catch
            {
                return "Chưa xếp loại";
            }
        }

        // 4. Tính điểm theo biểu thức động NCalc (An toàn với cột thiếu điểm và lỗi chia cho 0)
        public decimal? EvaluateGradeFormula(
            string formulaExpression,
            Dictionary<string, decimal> scores,
            IEnumerable<string>? allColumnCodes = null)
        {
            if (scores == null) return null;
            var nullableScores = scores.ToDictionary(kvp => kvp.Key, kvp => (decimal?)kvp.Value);
            return EvaluateGradeFormula(formulaExpression, nullableScores, allColumnCodes);
        }

        public decimal? EvaluateGradeFormula(
            string formulaExpression,
            Dictionary<string, decimal?> scores,
            IEnumerable<string>? allColumnCodes = null)
        {
            if (string.IsNullOrWhiteSpace(formulaExpression) || scores == null) return null;

            try
            {
                var expr = new Expression(formulaExpression);
                bool hasMissingOrNullColumn = false;

                expr.EvaluateParameter += (name, args) =>
                {
                    if (scores.TryGetValue(name, out var val) && val.HasValue)
                    {
                        args.Result = (double)val.Value;
                        return;
                    }

                    // Cột điểm chưa nhập (null hoặc thiếu trong scores) tuyệt đối không tự quy đổi thành 0.0
                    hasMissingOrNullColumn = true;
                };

                var result = expr.Evaluate();
                if (hasMissingOrNullColumn || result == null) return null;

                double numericResult = Convert.ToDouble(result);
                if (double.IsNaN(numericResult) || double.IsInfinity(numericResult))
                    return null;

                // INV-G3 FIX: Chặn biên [0, 10] cho kết quả công thức động NCalc để tránh ĐTB ngoài thang 10
                decimal clamped = Math.Clamp(Convert.ToDecimal(numericResult), 0m, 10m);
                return Math.Round(clamped, 2, MidpointRounding.AwayFromZero);
            }
            catch
            {
                return null;
            }
        }

        // 5. Đánh giá Học lực & Điều kiện lãnh Bí tích / Lên lớp
        public (string AcademicRank, bool IsEligibleForSacrament) EvaluateStudent(
            decimal? averageScore,
            double combinedAttendanceRate,
            string gradeLevel,
            int semester = 0)
        {
            if (!averageScore.HasValue) return ("Chưa đủ điểm", false);

            var avg = averageScore.Value;
            string rank;

            if (avg >= 9.0m && combinedAttendanceRate >= 90.0) rank = "Xuất sắc";
            else if (avg >= 8.0m && combinedAttendanceRate >= 80.0) rank = "Giỏi";
            else if (avg >= 6.5m && combinedAttendanceRate >= 70.0) rank = "Khá";
            else if (avg >= 5.0m && combinedAttendanceRate >= 60.0) rank = "Trung bình";
            else rank = "Yếu / Ở lại lớp";

            // FEAT-P3-04: Mở khóa chính thức điều kiện lãnh Bí tích (ĐTB >= 5.0 và Chuyên cần >= 80%)
            bool eligible = avg >= 5.0m && combinedAttendanceRate >= 80.0;
            return (rank, eligible);
        }
    }
}