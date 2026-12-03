using System.Text.RegularExpressions;

namespace PcCleaner.Core.Actions;

/// <summary>
/// Builds the raw explorer.exe command line by hand. <c>ProcessStartInfo.ArgumentList</c> would quote
/// <c>/select,C:\Program Files\x</c> as one token, which Explorer cannot parse (it opens Documents instead).
/// </summary>
internal static partial class ExplorerArgs
{
    [GeneratedRegex(@"^[A-Za-z]:\\")]
    private static partial Regex DrivePath();

    /// <summary><c>/select,"path"</c>, or null unless the path is a drive-letter path free of quotes and control characters.</summary>
    public static string? Select(string path) => Quote(path) is { } q ? "/select," + q : null;

    /// <summary><c>"folder"</c>, or null unless the folder is a drive-letter path free of quotes and control characters.</summary>
    public static string? Folder(string folder) => Quote(folder);

    // A trailing backslash before the closing quote ("C:\") would escape it (CommandLineToArgvW), so trailing
    // separators are trimmed; a bare drive root has no spaces and is emitted unquoted.
    private static string? Quote(string? p)
    {
        if (p is null || !DrivePath().IsMatch(p) || p.Any(c => c == '"' || char.IsControl(c))) return null;
        var t = p.TrimEnd('\\', '/');
        return t.Length == 2 ? t + '\\' : "\"" + t + "\"";
    }
}
