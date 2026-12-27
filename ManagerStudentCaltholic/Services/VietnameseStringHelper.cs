using System.Globalization;
using System.Text;

namespace ManagerStudentCaltholic.Services
{
    public static class VietnameseStringHelper
    {
        /// <summary>
        /// Loại bỏ dấu tiếng Việt, chuyển sang chữ thường không dấu và ký tự trắng (zero-regex single-pass).
        /// </summary>
        public static string RemoveDiacritics(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            var normalizedString = text.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(normalizedString.Length);

            foreach (var c in normalizedString)
            {
                if (c == 'đ' || c == 'Đ')
                {
                    sb.Append('d');
                    continue;
                }

                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }

                if (char.IsAsciiLetterOrDigit(c) || char.IsWhiteSpace(c))
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// Nhận diện các lớp Bí tích / Tuyên hứa (RL2, TS3, BĐ3, DB4 / Khối Dự Bị) dùng chung toàn hệ thống.
        /// </summary>
        public static bool IsSacramentClass(string? className, string? gradeLevel)
        {
            var clean = RemoveDiacritics(className ?? string.Empty).ToUpperInvariant();
            var grade = RemoveDiacritics(gradeLevel ?? string.Empty).ToUpperInvariant();
            return clean.Contains("RUOC LE 2") || clean.StartsWith("RL2") || clean.Contains("RL 2") ||
                   clean.Contains("THEM SUC 3") || clean.StartsWith("TS3") || clean.Contains("TS 3") ||
                   clean.Contains("BAO DONG 3") || clean.StartsWith("BD3") || clean.Contains("BD 3") ||
                   clean.Contains("DU BI 4") || clean.StartsWith("DB4") || clean.Contains("DB 4") ||
                   grade.Contains("DU BI");
        }
    }
}
