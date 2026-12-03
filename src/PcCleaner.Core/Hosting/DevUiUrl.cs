using System.Text.RegularExpressions;

namespace PcCleaner.Core.Hosting;

/// <summary>
/// Validates the debug-only <c>PCCLEANER_UI_URL</c> override: a bare loopback dev-server origin
/// (<c>http://localhost:PORT</c> or <c>http://127.0.0.1:PORT</c>) and nothing else.
/// </summary>
public static class DevUiUrl
{
    public const string EnvVar = "PCCLEANER_UI_URL";

    private static readonly Regex Origin = new(@"^http://(localhost|127\.0\.0\.1):(\d{1,5})/?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool TryParse(string? value, out Uri? origin)
    {
        origin = null;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var m = Origin.Match(value.Trim());
        if (!m.Success || !int.TryParse(m.Groups[2].Value, out var port) || port is < 1 or > 65535) return false;
        origin = new Uri($"http://{m.Groups[1].Value.ToLowerInvariant()}:{port}/");
        return true;
    }
}
