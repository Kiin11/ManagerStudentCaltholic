using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace ManagerStudentCaltholic.Services
{
    /// <summary>
    /// Đọc phiên bản Docker image đang chạy từ biến môi trường / file .env (ưu tiên APP_IMAGE_TAG, APP_VERSION)
    /// hoặc fallback sang appsettings.json (AppInfo:ImageTag / AppInfo:Version).
    /// Quy tắc định dạng hiển thị:
    /// - parish-app-v1.26.6-9.3  -> 26.6.9.3
    /// - parish-app-v1.26.6.9    -> 26.6.9
    /// - parish-app-v1.26.inf.1  -> 26.inf.1
    /// - parish-app-v1.26.5-hf1.2 -> 26.5.hf1.2
    /// - 27.01.1                 -> 27.01.1
    /// </summary>
    public static class AppVersionInfo
    {
        private static readonly Regex PrefixedVersionRegex = new(@"-v\d+\.(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex LeadingV1Regex = new(@"^v1\.(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex LeadingVNumberRegex = new(@"^v(\d.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string ImageTag { get; private set; } = "dev";
        public static string DisplayText { get; private set; } = "dev";
        public static string DetailedDisplayText { get; private set; } = "dev";
        public static string Source { get; private set; } = "default";

        public static void Initialize(IConfiguration? configuration, string? contentRootPath = null)
        {
            var resolved = Resolve(configuration, Environment.GetEnvironmentVariable, contentRootPath);
            ImageTag = resolved.ImageTag;
            DisplayText = resolved.DisplayText;
            DetailedDisplayText = resolved.DetailedDisplayText;
            Source = resolved.Source;
        }

        public static (string ImageTag, string DisplayText, string DetailedDisplayText, string Source) Resolve(
            IConfiguration? configuration,
            Func<string, string?>? envReader = null,
            string? dotEnvSearchRoot = null)
        {
            envReader ??= Environment.GetEnvironmentVariable;

            // 1. APP_IMAGE_TAG (env var hoặc IConfiguration)
            var raw = ReadNonEmpty(envReader("APP_IMAGE_TAG")) ?? ReadNonEmpty(configuration?["APP_IMAGE_TAG"]);
            if (raw != null)
                return BuildResult(raw, "env:APP_IMAGE_TAG");

            // 2. APP_VERSION (env var hoặc IConfiguration)
            raw = ReadNonEmpty(envReader("APP_VERSION")) ?? ReadNonEmpty(configuration?["APP_VERSION"]);
            if (raw != null)
                return BuildResult(raw, "env:APP_VERSION");

            // 3. appsettings.json AppInfo:ImageTag
            raw = ReadNonEmpty(configuration?["AppInfo:ImageTag"]);
            if (raw != null)
                return BuildResult(raw, "appsettings:AppInfo:ImageTag");

            // 4. appsettings.json AppInfo:Version
            raw = ReadNonEmpty(configuration?["AppInfo:Version"]);
            if (raw != null)
                return BuildResult(raw, "appsettings:AppInfo:Version");

            // 5. Đọc trực tiếp file .env ở contentRootPath hoặc thư mục cha (phục vụ chạy local không qua Docker)
            var dotEnvResult = ReadFromDotEnvFiles(dotEnvSearchRoot);
            if (dotEnvResult.Value != null)
                return BuildResult(dotEnvResult.Value, dotEnvResult.Source);

            // 6. Fallback mặc định
            return ("dev", "dev", "dev", "default");
        }

        public static (string ImageTag, string DisplayText) FormatVersion(string? rawValue)
        {
            var trimmed = rawValue?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
                return ("dev", "dev");

            // Nếu truyền full OCI ref (vd: ghcr.io/kiin11/parish-app:parish-app-v1.26.6-9.3), chỉ lấy phần tag sau dấu ':' cuối
            var colonIdx = trimmed.LastIndexOf(':');
            var slashAfterColon = colonIdx >= 0 && trimmed.IndexOf('/', colonIdx + 1) >= 0;
            var tag = (colonIdx >= 0 && !slashAfterColon && colonIdx < trimmed.Length - 1)
                ? trimmed[(colonIdx + 1)..].Trim()
                : trimmed;

            if (string.IsNullOrWhiteSpace(tag))
                return ("dev", "dev");

            string display;
            var prefixedMatch = PrefixedVersionRegex.Match(tag);
            if (prefixedMatch.Success)
            {
                display = prefixedMatch.Groups[1].Value.Replace('-', '.');
            }
            else
            {
                var v1Match = LeadingV1Regex.Match(tag);
                if (v1Match.Success)
                {
                    display = v1Match.Groups[1].Value.Replace('-', '.');
                }
                else
                {
                    var vNumMatch = LeadingVNumberRegex.Match(tag);
                    display = vNumMatch.Success
                        ? vNumMatch.Groups[1].Value.Replace('-', '.')
                        : tag;
                }
            }

            return (tag, display);
        }

        private static (string ImageTag, string DisplayText, string DetailedDisplayText, string Source) BuildResult(
            string rawValue,
            string source)
        {
            var (tag, display) = FormatVersion(rawValue);
            return (tag, display, tag, source);
        }

        private static string? ReadNonEmpty(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static (string? Value, string Source) ReadFromDotEnvFiles(string? searchRoot)
        {
            if (string.IsNullOrWhiteSpace(searchRoot))
                return (null, "default");

            var candidates = new List<string> { Path.Combine(searchRoot, ".env") };
            var parent = Directory.GetParent(searchRoot);
            if (parent != null)
                candidates.Add(Path.Combine(parent.FullName, ".env"));

            foreach (var envPath in candidates)
            {
                if (!File.Exists(envPath))
                    continue;

                try
                {
                    string? appImageTag = null;
                    string? appVersion = null;

                    foreach (var rawLine in File.ReadLines(envPath))
                    {
                        var line = rawLine.Trim();
                        if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                            continue;

                        if (line.StartsWith("export ", StringComparison.Ordinal))
                            line = line[7..].TrimStart();

                        var eqIdx = line.IndexOf('=');
                        if (eqIdx <= 0)
                            continue;

                        var key = line[..eqIdx].Trim();
                        if (!string.Equals(key, "APP_IMAGE_TAG", StringComparison.Ordinal) &&
                            !string.Equals(key, "APP_VERSION", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var value = StripQuotes(line[(eqIdx + 1)..].Trim());
                        if (string.IsNullOrWhiteSpace(value))
                            continue;

                        if (string.Equals(key, "APP_IMAGE_TAG", StringComparison.Ordinal))
                            appImageTag = value;
                        else
                            appVersion = value;
                    }

                    if (appImageTag != null)
                        return (appImageTag, ".env:APP_IMAGE_TAG");
                    if (appVersion != null)
                        return (appVersion, ".env:APP_VERSION");
                }
                catch
                {
                    // Bỏ qua lỗi đọc file .env để không làm gián đoạn khởi động ứng dụng
                }
            }

            return (null, "default");
        }

        private static string StripQuotes(string value)
        {
            if (value.Length >= 2 &&
                ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
            {
                return value[1..^1].Trim();
            }

            return value;
        }
    }
}
