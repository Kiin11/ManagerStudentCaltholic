using System.Globalization;
using ManagerStudentCaltholic.Models.DTOs;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// FEAT-P6-02 (TASK-ATT-03 / Patch #4): Bộ máy tính điểm Chuyên cần Kết hợp (Hybrid Formula Engine).
    /// Hỗ trợ đồng thời quy tắc đơn giá từng buổi (PER_SESSION) và điều kiện so sánh (=, BETWEEN, >, <)
    /// với 3 chế độ khớp (BEST_SINGLE_MATCH | FIRST_MATCH | SUM_ALL_MATCHED), cảnh báo mốc 0 cho '< K',
    /// làm tròn ở bước cuối cùng và chặn biên tuyệt đối [0.0, 10.0].
    /// </summary>
    public static class AttendanceHybridFormulaEngine
    {
        public static (bool IsValid, string? ErrorMessage, List<string> Warnings) ValidateFormula(AttendanceHybridFormulaDto? formula)
        {
            var warnings = new List<string>();
            if (formula == null)
            {
                return (false, "Cấu hình công thức không được để trống.", warnings);
            }

            if (formula.BaseScore < 0.0m || formula.BaseScore > 10.0m)
            {
                return (false, "Điểm gốc mặc định phải nằm trong khoảng từ 0.0 đến 10.0.", warnings);
            }

            if (formula.RoundingDecimals is < 1 or > 2)
            {
                return (false, "Số chữ số làm tròn chỉ hỗ trợ 1 hoặc 2 chữ số thập phân.", warnings);
            }

            foreach (var criterion in formula.Criteria ?? new List<AttendanceFormulaCriterionDto>())
            {
                if (!criterion.Enabled) continue;

                foreach (var ps in criterion.PerSessionRules ?? new List<AttendancePerSessionRuleDto>())
                {
                    if (!ps.Enabled) continue;
                    if (ps.PointsPerSession < 0.0m || ps.PointsPerSession > 10.0m)
                    {
                        return (false, $"Đơn giá mỗi buổi ở tiêu chí '{criterion.Label}' phải nằm trong [0.0, 10.0].", warnings);
                    }
                }

                var condGroup = criterion.ConditionalRules;
                if (condGroup == null || !condGroup.Enabled || condGroup.Conditions == null) continue;

                var ranges = new List<(int Min, int Max, int Index)>();
                for (int i = 0; i < condGroup.Conditions.Count; i++)
                {
                    var cond = condGroup.Conditions[i];
                    if (cond.Points < 0.0m || cond.Points > 10.0m)
                    {
                        return (false, $"Mức điểm điều kiện ở tiêu chí '{criterion.Label}' phải nằm trong [0.0, 10.0].", warnings);
                    }

                    var op = (cond.Operator ?? string.Empty).Trim().ToUpperInvariant();
                    switch (op)
                    {
                        case AttendanceFormulaOperators.EqualsOp:
                            if (!cond.Value.HasValue || cond.Value.Value < 0)
                                return (false, $"Điều kiện Bằng (=) ở tiêu chí '{criterion.Label}' cần giá trị số buổi >= 0.", warnings);
                            ranges.Add((cond.Value.Value, cond.Value.Value, i));
                            break;

                        case AttendanceFormulaOperators.BetweenOp:
                            if (!cond.MinValue.HasValue || !cond.MaxValue.HasValue || cond.MinValue.Value < 0 || cond.MaxValue.Value < cond.MinValue.Value)
                                return (false, $"Điều kiện Trong khoảng ở tiêu chí '{criterion.Label}' yêu cầu 0 <= Từ <= Đến.", warnings);
                            ranges.Add((cond.MinValue.Value, cond.MaxValue.Value, i));
                            break;

                        case AttendanceFormulaOperators.GreaterThanOp:
                            if (!cond.Value.HasValue || cond.Value.Value < 0)
                                return (false, $"Điều kiện Lớn hơn (>) ở tiêu chí '{criterion.Label}' cần giá trị >= 0.", warnings);
                            ranges.Add((cond.Value.Value + 1, int.MaxValue, i));
                            break;

                        case AttendanceFormulaOperators.LessThanOp:
                            if (!cond.Value.HasValue || cond.Value.Value < 1)
                                return (false, $"Điều kiện Nhỏ hơn (<) ở tiêu chí '{criterion.Label}' cần giá trị >= 1.", warnings);
                            warnings.Add($"Lưu ý ({criterion.Label}): Điều kiện < {cond.Value.Value} bao gồm cả trường hợp 0 buổi. Nếu muốn loại trừ 0 buổi, hãy dùng khoảng 1 - {cond.Value.Value - 1}.");
                            ranges.Add((0, cond.Value.Value - 1, i));
                            break;

                        default:
                            return (false, $"Toán tử '{cond.Operator}' ở tiêu chí '{criterion.Label}' không được hỗ trợ.", warnings);
                    }
                }

                // Patch #4: Với FIRST_MATCH, chặn lưu nếu phát hiện 2 khoảng giá trị giao nhau trên cùng một trạng thái
                var matchMode = (condGroup.MatchMode ?? AttendanceFormulaMatchModes.BestSingleMatch).Trim().ToUpperInvariant();
                if (matchMode == AttendanceFormulaMatchModes.FirstMatch)
                {
                    for (int a = 0; a < ranges.Count; a++)
                    {
                        for (int b = a + 1; b < ranges.Count; b++)
                        {
                            if (ranges[a].Min <= ranges[b].Max && ranges[b].Min <= ranges[a].Max)
                            {
                                return (false, $"Tiêu chí '{criterion.Label}' (chế độ FIRST_MATCH) có 2 điều kiện bị chồng lấn khoảng số buổi.", warnings);
                            }
                        }
                    }
                }
            }

            return (true, null, warnings);
        }

        public static AttendanceScoreCalculationResultDto Calculate(
            StudentAttendanceCountersDto counters,
            AttendanceHybridFormulaDto formula)
        {
            counters ??= new StudentAttendanceCountersDto();
            formula ??= AttendanceHybridFormulaDto.CreateDefault();

            decimal totalDelta = 0m;
            var breakdownParts = new List<string>
            {
                $"Điểm gốc: {formula.BaseScore.ToString("0.0", CultureInfo.InvariantCulture)}"
            };
            var warnings = new List<string>();

            foreach (var criterion in formula.Criteria ?? new List<AttendanceFormulaCriterionDto>())
            {
                if (!criterion.Enabled) continue;

                decimal criterionDelta = 0m;

                // Loại 1: Tính theo đơn giá từng buổi (PER_SESSION)
                if (criterion.PerSessionRules != null)
                {
                    foreach (var rule in criterion.PerSessionRules)
                    {
                        if (!rule.Enabled || rule.PointsPerSession == 0m) continue;

                        int sessionCount = ResolveSessionCount(counters, criterion.Id, rule.TargetStatus);
                        decimal sign = IsSubtract(rule.Operation) ? -1m : 1m;
                        decimal delta = sessionCount * rule.PointsPerSession * sign;
                        criterionDelta += delta;
                    }
                }

                // Loại 2: Tính theo điều kiện số buổi (CONDITIONAL_RULES)
                var condGroup = criterion.ConditionalRules;
                if (condGroup != null && condGroup.Enabled && condGroup.Conditions != null && condGroup.Conditions.Count > 0)
                {
                    int targetCount = ResolveSessionCount(counters, criterion.Id, condGroup.TargetStatus);
                    var matchedDeltas = new List<decimal>();

                    foreach (var cond in condGroup.Conditions)
                    {
                        var op = (cond.Operator ?? string.Empty).Trim().ToUpperInvariant();
                        if (op == AttendanceFormulaOperators.LessThanOp && cond.Value is >= 1)
                        {
                            warnings.Add($"Điều kiện < {cond.Value.Value} ({criterion.Label}) bao gồm cả 0 buổi.");
                        }

                        if (IsConditionMatched(targetCount, cond))
                        {
                            decimal sign = IsSubtract(cond.Operation) ? -1m : 1m;
                            matchedDeltas.Add(cond.Points * sign);
                        }
                    }

                    if (matchedDeltas.Count > 0)
                    {
                        var mode = (condGroup.MatchMode ?? AttendanceFormulaMatchModes.BestSingleMatch).Trim().ToUpperInvariant();
                        decimal condDelta = mode switch
                        {
                            AttendanceFormulaMatchModes.FirstMatch => matchedDeltas[0],
                            AttendanceFormulaMatchModes.SumAllMatched => matchedDeltas.Sum(),
                            _ => matchedDeltas
                                .OrderByDescending(d => Math.Abs(d))
                                .ThenByDescending(d => d)
                                .First()
                        };
                        criterionDelta += condDelta;
                    }
                }

                totalDelta += criterionDelta;
                string shortLabel = criterion.Id switch
                {
                    "thursday_mass" => "Lễ T5",
                    "sunday_class" => "Học CN",
                    "sunday_mass" => "Lễ CN",
                    _ => string.IsNullOrWhiteSpace(criterion.Label) ? criterion.Id : criterion.Label
                };

                string formattedDelta = criterionDelta >= 0m
                    ? $"+{criterionDelta.ToString("0.##", CultureInfo.InvariantCulture)}"
                    : criterionDelta.ToString("0.##", CultureInfo.InvariantCulture);
                breakdownParts.Add($"{shortLabel}: {formattedDelta}");
            }

            decimal rawScore = formula.BaseScore + totalDelta;
            int decimals = formula.RoundingDecimals == 2 ? 2 : 1;
            decimal rounded = Math.Round(rawScore, decimals, MidpointRounding.AwayFromZero);

            // Chặn biên cứng bắt buộc [0.0, 10.0] (không bao giờ âm dù cấu hình minScore sai)
            decimal minBound = Math.Max(0.0m, formula.MinScore);
            decimal maxBound = Math.Min(10.0m, formula.MaxScore <= 0m ? 10.0m : formula.MaxScore);
            if (minBound > maxBound) minBound = 0.0m;

            bool clampedZero = rounded < minBound;
            bool clampedMax = rounded > maxBound;
            decimal finalScore = Math.Min(maxBound, Math.Max(minBound, rounded));

            string clampNote = clampedZero
                ? " (Chặn dưới >= 0.0)"
                : clampedMax ? $" (Chặn trên <= {maxBound.ToString("0.0", CultureInfo.InvariantCulture)})" : string.Empty;

            breakdownParts.Add($"Gợi ý: {finalScore.ToString(decimals == 2 ? "0.00" : "0.0", CultureInfo.InvariantCulture)}/10{clampNote}");

            return new AttendanceScoreCalculationResultDto
            {
                RawScore = rawScore,
                SuggestedScore = finalScore,
                WasClampedToZero = clampedZero,
                WasClampedToMax = clampedMax,
                Breakdown = string.Join(" | ", breakdownParts),
                Warnings = warnings.Distinct().ToList()
            };
        }

        public static int ResolveSessionCount(StudentAttendanceCountersDto counters, string? criterionId, string? targetStatus)
        {
            var id = (criterionId ?? string.Empty).Trim().ToLowerInvariant();
            var status = (targetStatus ?? string.Empty).Trim().ToUpperInvariant();

            return id switch
            {
                "thursday_mass" => status switch
                {
                    "PRESENT" or "LINED_UP" => counters.ThursdayMassPresent,
                    "ABSENT" or "ABSENT_UNEXCUSED" or "ABSENT_UNPERMITTED" => counters.ThursdayMassAbsent,
                    _ => 0
                },
                "sunday_class" => status switch
                {
                    "PRESENT" or "LINED_UP" => counters.SundayClassPresent,
                    "LATE" => counters.SundayClassLate,
                    "ABSENT_EXCUSED" or "ABSENT_PERMITTED" => counters.SundayClassAbsentExcused,
                    "ABSENT_UNEXCUSED" or "ABSENT_UNPERMITTED" => counters.SundayClassAbsentUnexcused,
                    _ => 0
                },
                "sunday_mass" => status switch
                {
                    "LINED_UP" => counters.SundayMassLinedUp,
                    "PRESENT" => counters.SundayMassPresent,
                    "LATE" => counters.SundayMassLate,
                    "ABSENT_EXCUSED" or "ABSENT_PERMITTED" => counters.SundayMassAbsentExcused,
                    "ABSENT_UNEXCUSED" or "ABSENT_UNPERMITTED" => counters.SundayMassAbsentUnexcused,
                    _ => 0
                },
                _ => 0
            };
        }

        private static bool IsConditionMatched(int count, AttendanceConditionItemDto cond)
        {
            var op = (cond.Operator ?? string.Empty).Trim().ToUpperInvariant();
            return op switch
            {
                AttendanceFormulaOperators.EqualsOp => cond.Value.HasValue && count == cond.Value.Value,
                AttendanceFormulaOperators.BetweenOp => cond.MinValue.HasValue && cond.MaxValue.HasValue && count >= cond.MinValue.Value && count <= cond.MaxValue.Value,
                AttendanceFormulaOperators.GreaterThanOp => cond.Value.HasValue && count > cond.Value.Value,
                AttendanceFormulaOperators.LessThanOp => cond.Value.HasValue && count < cond.Value.Value,
                _ => false
            };
        }

        private static bool IsSubtract(string? operation) =>
            string.Equals(operation?.Trim(), AttendanceFormulaOperations.Subtract, StringComparison.OrdinalIgnoreCase);
    }
}
