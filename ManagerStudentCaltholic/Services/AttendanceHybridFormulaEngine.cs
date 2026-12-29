using System.Globalization;
using System.Text;
using ManagerStudentCaltholic.Models.DTOs;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// FEAT-P6-02 / FEAT-ATT-SAMPLE: Bộ máy tính điểm Chuyên cần.
    /// Hỗ trợ 2 chế độ:
    /// - PARISH_STANDARD (Quy ước 2026-2027): 3 cột phụ (CC Đi học, CC Đi lễ CN, Điểm cộng Lễ T5 cộng vào TB Chuyên cần).
    /// - HYBRID_LEGACY: Công thức kết hợp cũ (PER_SESSION + CONDITIONAL_RULES) để tương thích ngược.
    /// </summary>
    public static class AttendanceHybridFormulaEngine
    {
        /// <summary>
        /// PDF 2026-2027 trang 3: Cột "Tham dự Thánh lễ Chúa nhật hàng tuần" bắt buộc từ Khai tâm 2 trở lên;
        /// KHÔNG áp dụng cho Tiền khai tâm, Khai tâm 1A và Khai tâm 1B.
        /// </summary>
        public static bool IsSundayMassExemptClass(string? className, string? gradeLevel)
        {
            string combined = NormalizeText($"{gradeLevel} {className}");
            if (string.IsNullOrEmpty(combined)) return false;

            if (combined.Contains("tien khai tam", StringComparison.Ordinal)
                || combined.Contains("khai tam 1a", StringComparison.Ordinal)
                || combined.Contains("khai tam 1b", StringComparison.Ordinal)
                || combined.Contains("kt1a", StringComparison.Ordinal)
                || combined.Contains("kt1b", StringComparison.Ordinal)
                || combined.Contains("kt 1a", StringComparison.Ordinal)
                || combined.Contains("kt 1b", StringComparison.Ordinal))
            {
                return true;
            }

            // Khớp chính xác token "tkt" để tránh false positive
            var tokens = combined.Split(new[] { ' ', '-', '_', '/', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
            return tokens.Contains("tkt", StringComparer.Ordinal);
        }

        public static (bool IsValid, string? ErrorMessage, List<string> Warnings) ValidateFormula(AttendanceHybridFormulaDto? formula)
        {
            var warnings = new List<string>();
            if (formula == null)
            {
                return (false, "Cấu hình công thức không được để trống.", warnings);
            }

            if (string.Equals(formula.FormulaMode, AttendanceFormulaModes.ParishStandard, StringComparison.OrdinalIgnoreCase))
            {
                return ValidateParishStandard(formula, warnings);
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

        private static (bool IsValid, string? ErrorMessage, List<string> Warnings) ValidateParishStandard(
            AttendanceHybridFormulaDto formula,
            List<string> warnings)
        {
            if (formula.RoundingDecimals is < 1 or > 2)
            {
                return (false, "Số chữ số làm tròn chỉ hỗ trợ 1 hoặc 2 chữ số thập phân.", warnings);
            }

            var rule = formula.ParishRule;
            if (rule == null)
            {
                return (false, "Thiếu cấu hình Quy ước tính điểm Giáo xứ (parishRule).", warnings);
            }

            var cr = rule.ClassRule;
            if (cr == null)
            {
                return (false, "Thiếu quy tắc cột CC Đi học Giáo lý.", warnings);
            }

            if (cr.BaseScore < 0m || cr.BaseScore > 10m)
            {
                return (false, "Điểm gốc CC Đi học phải nằm trong khoảng [0.0, 10.0].", warnings);
            }

            if (cr.ExtraExcusedPenaltyPerSession < 0m || cr.ExtraUnexcusedPenaltyPerSession < 0m || cr.LatePenaltyPerSession < 0m)
            {
                return (false, "Các mức trừ điểm CC Đi học phải >= 0.", warnings);
            }

            foreach (var t in cr.ExcusedTiers ?? new List<ClassExcusedTierDto>())
            {
                if (t.MinAbsent < 0 || t.MaxAbsent < t.MinAbsent || t.Score < 0m || t.Score > 10m)
                {
                    return (false, "Bậc nghỉ có phép (CC Đi học) không hợp lệ (số buổi >= 0, điểm trong [0, 10]).", warnings);
                }
            }

            foreach (var t in cr.UnexcusedTiers ?? new List<ClassUnexcusedTierDto>())
            {
                if (t.AbsentCount < 1 || t.Score < 0m || t.Score > 10m || t.RemindedScore < 0m || t.RemindedScore > 10m)
                {
                    return (false, "Bậc nghỉ không phép (CC Đi học) không hợp lệ (số buổi >= 1, điểm trong [0, 10]).", warnings);
                }
            }

            var mr = rule.SundayMassRule;
            if (mr == null)
            {
                return (false, "Thiếu quy tắc cột CC Đi lễ Chúa nhật.", warnings);
            }

            if (mr.NonLinedUpDivisor < 1)
            {
                return (false, "Hệ số quy đổi buổi đi lễ không xếp hàng phải >= 1.", warnings);
            }

            if (mr.MinScoreWhenAnyAttended < 0m || mr.MinScoreWhenAnyAttended > 10m)
            {
                return (false, "Điểm tối thiểu khi có đi lễ phải nằm trong [0.0, 10.0].", warnings);
            }

            if (!string.IsNullOrWhiteSpace(mr.ExcludeBeforeDate)
                && !DateTime.TryParseExact(mr.ExcludeBeforeDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                return (false, "Ngày bắt đầu tính Lễ CN (excludeBeforeDate) phải có định dạng yyyy-MM-dd.", warnings);
            }

            foreach (var t in mr.Tiers ?? new List<SundayMassTierDto>())
            {
                if (t.MinEffective < 0 || t.MaxEffective < t.MinEffective || t.Score < 0m || t.Score > 10m)
                {
                    return (false, "Thang điểm CC Đi lễ CN không hợp lệ (số buổi >= 0, điểm trong [0, 10]).", warnings);
                }
            }

            var tr = rule.ThursdayBonusRule;
            if (tr == null)
            {
                return (false, "Thiếu quy tắc điểm cộng Lễ Thứ 5.", warnings);
            }

            if (tr.PointsPerSession < 0m || tr.PointsPerSession > 5m)
            {
                return (false, "Điểm cộng mỗi buổi Lễ Thứ 5 phải nằm trong [0.0, 5.0].", warnings);
            }

            if (tr.MaxBonusPoints < 0m || tr.MaxBonusPoints > 5m)
            {
                return (false, "Trần điểm cộng Lễ Thứ 5 phải nằm trong [0.0, 5.0].", warnings);
            }

            return (true, null, warnings);
        }

        public static AttendanceScoreCalculationResultDto Calculate(
            StudentAttendanceCountersDto counters,
            AttendanceHybridFormulaDto formula)
        {
            counters ??= new StudentAttendanceCountersDto();
            formula ??= AttendanceHybridFormulaDto.CreateDefault();

            if (string.Equals(formula.FormulaMode, AttendanceFormulaModes.ParishStandard, StringComparison.OrdinalIgnoreCase)
                && formula.ParishRule != null)
            {
                return CalculateParishStandard(counters, formula);
            }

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

        private static AttendanceScoreCalculationResultDto CalculateParishStandard(
            StudentAttendanceCountersDto counters,
            AttendanceHybridFormulaDto formula)
        {
            var pr = formula.ParishRule!;
            var cr = pr.ClassRule ?? new ClassAbsenceRuleDto();
            var mr = pr.SundayMassRule ?? new SundayMassRuleDto();
            var tr = pr.ThursdayBonusRule ?? new ThursdayBonusRuleDto();

            var alerts = new List<string>();
            var warnings = new List<string>();

            // 1. CỘT PHỤ 1: CC Đi học Giáo lý hàng tuần
            decimal baseClass = Math.Clamp(cr.BaseScore, 0m, 10m);
            decimal excusedScore = ResolveExcusedClassScore(counters.SundayClassAbsentExcused, baseClass, cr);
            decimal excusedPenalty = Math.Max(0m, baseClass - excusedScore);

            decimal unexcusedScore = ResolveUnexcusedClassScore(
                counters.SundayClassAbsentUnexcused,
                counters.SundayClassUnexcusedRemindedOnTime,
                baseClass,
                cr);
            decimal unexcusedPenalty = Math.Max(0m, baseClass - unexcusedScore);

            decimal latePenalty = Math.Max(0m, counters.SundayClassLate * cr.LatePenaltyPerSession);

            decimal classScore = Math.Clamp(
                Math.Round(baseClass - excusedPenalty - unexcusedPenalty - latePenalty, 2, MidpointRounding.AwayFromZero),
                0.00m,
                10.00m);

            if (counters.SundayClassAbsentExcused >= cr.ExcusedAlertThreshold)
            {
                alerts.Add($"Vắng học Giáo lý có phép {counters.SundayClassAbsentExcused} buổi (≥ {cr.ExcusedAlertThreshold}): Báo Trưởng khối & Phó chuyên môn hướng dẫn xử lý.");
            }

            if (counters.SundayClassAbsentUnexcused >= cr.UnexcusedBoardAlertThreshold)
            {
                alerts.Add($"Vắng học Giáo lý không phép {counters.SundayClassAbsentUnexcused} buổi (≥ {cr.UnexcusedBoardAlertThreshold}): Báo Trưởng khối & Phó chuyên môn mời TN và PH gặp Cha Đặc trách.");
            }
            else if (counters.SundayClassAbsentUnexcused >= cr.UnexcusedParentAlertThreshold)
            {
                alerts.Add($"Vắng học Giáo lý không phép {counters.SundayClassAbsentUnexcused} buổi (≥ {cr.UnexcusedParentAlertThreshold}): Cần thông báo ngay cho Phụ huynh.");
            }

            // 2. CỘT PHỤ 2: CC Tham dự Thánh lễ Chúa nhật hàng tuần
            decimal? sunMassScore = null;
            int effectiveSunSessions = 0;

            if (mr.IncludeSundayMass)
            {
                int linedUp = Math.Max(0, counters.SundayMassLinedUp);
                int nonLinedUp = Math.Max(0, counters.SundayMassPresent) + Math.Max(0, counters.SundayMassLate);
                int divisor = Math.Max(1, mr.NonLinedUpDivisor);
                effectiveSunSessions = linedUp + (nonLinedUp / divisor);

                if (linedUp == 0 && nonLinedUp == 0)
                {
                    sunMassScore = 0.00m;
                    alerts.Add("Không xếp hàng và không tham dự Thánh lễ CN buổi nào (0 điểm cột Đi lễ): Cần kịp thời trao đổi với PH.");
                }
                else if (effectiveSunSessions == 0 && nonLinedUp > 0)
                {
                    sunMassScore = Math.Clamp(mr.MinScoreWhenAnyAttended, 0m, 10m);
                }
                else
                {
                    sunMassScore = ResolveSundayMassScore(effectiveSunSessions, mr);
                }
            }

            // 3. Điểm trung bình cộng Chuyên cần trước thưởng Lễ T5
            decimal avgBeforeBonus = mr.IncludeSundayMass && sunMassScore.HasValue
                ? Math.Round((classScore + sunMassScore.Value) / 2m, 2, MidpointRounding.AwayFromZero)
                : classScore;

            // 4. CỘT PHỤ 3: Điểm cộng Lễ Thứ 5 (cộng vào TB Chuyên cần sau khi tính, tối đa 2.50đ)
            decimal thuBonus = 0.00m;
            bool eligibleGift = false;
            if (tr.Enabled)
            {
                int thuPresent = Math.Max(0, counters.ThursdayMassPresent);
                thuBonus = Math.Min(
                    Math.Max(0m, tr.MaxBonusPoints),
                    Math.Round(thuPresent * Math.Max(0m, tr.PointsPerSession), 2, MidpointRounding.AwayFromZero));
                eligibleGift = thuPresent >= tr.GiftMinSessions;
            }

            // 5. Điểm Chuyên cần chính cuối cùng (chặn [0, 10]; điểm dư không cộng dồn HK sau)
            decimal rawFinal = avgBeforeBonus + thuBonus;
            int decimals = formula.RoundingDecimals == 2 ? 2 : 1;
            string fmt = decimals == 2 ? "0.00" : "0.0";
            decimal rounded = Math.Round(rawFinal, decimals, MidpointRounding.AwayFromZero);

            bool clampedZero = rounded < 0.0m;
            bool clampedMax = rounded > 10.0m;
            decimal finalScore = Math.Min(10.0m, Math.Max(0.0m, rounded));

            string classPart = $"CC Đi học: {classScore.ToString("0.00", CultureInfo.InvariantCulture)}";
            string unexcusedTag = counters.SundayClassAbsentUnexcused > 0 && counters.SundayClassUnexcusedRemindedOnTime
                ? " (KP nhắc xin đúng hạn)"
                : string.Empty;
            string sunPart = mr.IncludeSundayMass && sunMassScore.HasValue
                ? $"CC Lễ CN: {sunMassScore.Value.ToString("0.00", CultureInfo.InvariantCulture)} ({effectiveSunSessions} buổi QĐ)"
                : "CC Lễ CN: Miễn";
            string avgPart = mr.IncludeSundayMass
                ? $"TB: {avgBeforeBonus.ToString("0.00", CultureInfo.InvariantCulture)}"
                : $"TB: {avgBeforeBonus.ToString("0.00", CultureInfo.InvariantCulture)} (chỉ Đi học)";
            string thuPart = tr.Enabled
                ? $"Cộng Lễ T5: +{thuBonus.ToString("0.00", CultureInfo.InvariantCulture)} ({counters.ThursdayMassPresent} buổi)"
                : "Cộng Lễ T5: Tắt";
            string clampNote = clampedMax
                ? " (Trần 10.0 - điểm dư không cộng dồn HK sau)"
                : clampedZero ? " (Chặn dưới >= 0.0)" : string.Empty;

            string breakdown = $"{classPart}{unexcusedTag} | {sunPart} => {avgPart} | {thuPart} => Chuyên cần: {finalScore.ToString(fmt, CultureInfo.InvariantCulture)}/10{clampNote}";

            return new AttendanceScoreCalculationResultDto
            {
                RawScore = rawFinal,
                SuggestedScore = finalScore,
                ClassAttendanceScore = classScore,
                SundayMassAttendanceScore = sunMassScore,
                AttendanceAverageBeforeBonus = avgBeforeBonus,
                ThursdayBonusScore = thuBonus,
                SundayMassIncluded = mr.IncludeSundayMass,
                EffectiveSundayMassSessions = effectiveSunSessions,
                EligibleForThursdayGift = eligibleGift,
                WasClampedToZero = clampedZero,
                WasClampedToMax = clampedMax,
                Breakdown = breakdown,
                Warnings = warnings,
                DisciplineAlerts = alerts
            };
        }

        private static decimal ResolveExcusedClassScore(int excusedCount, decimal baseScore, ClassAbsenceRuleDto cr)
        {
            if (excusedCount <= 0) return baseScore;
            var tiers = cr.ExcusedTiers;
            if (tiers == null || tiers.Count == 0) return baseScore;

            var match = tiers.FirstOrDefault(t => excusedCount >= t.MinAbsent && excusedCount <= t.MaxAbsent);
            if (match != null) return Math.Clamp(match.Score, 0m, 10m);

            var highest = tiers.OrderByDescending(t => t.MaxAbsent).First();
            if (excusedCount > highest.MaxAbsent)
            {
                int extra = excusedCount - highest.MaxAbsent;
                return Math.Clamp(highest.Score - (extra * cr.ExtraExcusedPenaltyPerSession), 0m, 10m);
            }

            // INV-G4 FIX: Bảo toàn tính đơn điệu giảm khi khoảng cấu hình có lỗ hổng (gap) —
            // rơi về bậc gần nhất phía dưới thay vì nhảy ngược lên baseScore (10.0).
            var nearestLower = tiers
                .Where(t => t.MaxAbsent < excusedCount)
                .OrderByDescending(t => t.MaxAbsent)
                .FirstOrDefault();
            if (nearestLower != null)
            {
                return Math.Clamp(nearestLower.Score, 0m, 10m);
            }

            return baseScore;
        }

        private static decimal ResolveUnexcusedClassScore(int unexcusedCount, bool remindedOnTime, decimal baseScore, ClassAbsenceRuleDto cr)
        {
            if (unexcusedCount <= 0) return baseScore;
            var tiers = cr.UnexcusedTiers;
            if (tiers == null || tiers.Count == 0)
            {
                return Math.Clamp(baseScore - (unexcusedCount * cr.ExtraUnexcusedPenaltyPerSession), 0m, 10m);
            }

            var match = tiers.FirstOrDefault(t => t.AbsentCount == unexcusedCount);
            if (match != null)
            {
                return Math.Clamp(remindedOnTime ? match.RemindedScore : match.Score, 0m, 10m);
            }

            var highest = tiers.OrderByDescending(t => t.AbsentCount).First();
            if (unexcusedCount > highest.AbsentCount)
            {
                int extra = unexcusedCount - highest.AbsentCount;
                decimal anchor = remindedOnTime ? highest.RemindedScore : highest.Score;
                return Math.Clamp(anchor - (extra * cr.ExtraUnexcusedPenaltyPerSession), 0m, 10m);
            }

            // INV-G4 FIX: Bảo toàn tính đơn điệu giảm khi danh sách UnexcusedTiers bị khuyết số buổi ở giữa.
            var nearestLower = tiers
                .Where(t => t.AbsentCount < unexcusedCount)
                .OrderByDescending(t => t.AbsentCount)
                .FirstOrDefault();
            if (nearestLower != null)
            {
                decimal anchor = remindedOnTime ? nearestLower.RemindedScore : nearestLower.Score;
                return Math.Clamp(anchor, 0m, 10m);
            }

            return baseScore;
        }

        private static decimal ResolveSundayMassScore(int effectiveSessions, SundayMassRuleDto mr)
        {
            var tiers = mr.Tiers;
            if (tiers == null || tiers.Count == 0) return 0m;

            var match = tiers.FirstOrDefault(t => effectiveSessions >= t.MinEffective && effectiveSessions <= t.MaxEffective);
            if (match != null) return Math.Clamp(match.Score, 0m, 10m);

            var highest = tiers.OrderByDescending(t => t.MaxEffective).First();
            if (effectiveSessions > highest.MaxEffective) return Math.Clamp(highest.Score, 0m, 10m);

            // INV-G4 FIX: Bảo toàn tính đơn điệu tăng khi danh sách bậc Lễ CN bị khuyết khoảng ở giữa —
            // rơi về bậc gần nhất phía dưới thay vì rớt thẳng về 0.0.
            var nearestLower = tiers
                .Where(t => t.MaxEffective < effectiveSessions)
                .OrderByDescending(t => t.MaxEffective)
                .FirstOrDefault();
            if (nearestLower != null)
            {
                return Math.Clamp(nearestLower.Score, 0m, 10m);
            }

            return 0m;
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

        private static string NormalizeText(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            var normalized = input.Trim().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(normalized.Length);
            foreach (var c in normalized)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(c);
                }
            }
            return sb.ToString()
                .Normalize(NormalizationForm.FormC)
                .Replace('đ', 'd')
                .Replace('Đ', 'D')
                .ToLowerInvariant();
        }
    }
}
