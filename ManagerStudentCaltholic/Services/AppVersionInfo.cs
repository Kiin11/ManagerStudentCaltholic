using System.Reflection;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// Cung cấp thông tin phiên bản ứng dụng đang chạy từ Assembly metadata (<Version> trong .csproj + commit hash nếu có).
    /// </summary>
    public static class AppVersionInfo
    {
        public static string SemanticVersion { get; }
        public static string? CommitShortHash { get; }
        public static string DisplayText { get; }
        public static string DetailedDisplayText { get; }

        static AppVersionInfo()
        {
            var assembly = typeof(AppVersionInfo).Assembly;
            var raw = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? assembly.GetName().Version?.ToString(3);

            (SemanticVersion, CommitShortHash) = ParseInformationalVersion(raw);
            DisplayText = $"v{SemanticVersion}";
            DetailedDisplayText = string.IsNullOrEmpty(CommitShortHash)
                ? DisplayText
                : $"{DisplayText} ({CommitShortHash})";
        }

        public static (string SemanticVersion, string? CommitShortHash) ParseInformationalVersion(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return ("1.0.0", null);
            }

            var parts = raw.Split('+', 2, StringSplitOptions.None);
            var semVer = parts[0].Trim();
            if (string.IsNullOrWhiteSpace(semVer))
            {
                semVer = "1.0.0";
            }

            string? shortHash = null;
            if (parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[1]))
            {
                var trimmedHash = parts[1].Trim();
                shortHash = trimmedHash.Length > 7 ? trimmedHash[..7] : trimmedHash;
            }

            return (semVer, shortHash);
        }
    }
}
