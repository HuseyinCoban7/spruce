using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PcCleaner.Core.Apps;

/// <summary>Valve KeyValues (VDF/ACF) parser. Values are <see cref="string"/> or nested
/// <c>IReadOnlyDictionary&lt;string, object&gt;</c>; keys are case-insensitive. Malformed text yields an empty dictionary.</summary>
public static class Vdf
{
    public static IReadOnlyDictionary<string, object> Parse(string text)
    {
        try
        {
            var pos = 0;
            var result = ReadBlock(text ?? "", ref pos, depth: 0);
            return result ?? Empty();
        }
        catch (FormatException)
        {
            return Empty();
        }
    }

    private static Dictionary<string, object> Empty() => new(StringComparer.OrdinalIgnoreCase);

    private const int MaxDepth = 64;

    private static Dictionary<string, object>? ReadBlock(string s, ref int pos, int depth)
    {
        if (depth > MaxDepth) throw new FormatException("nesting too deep");
        var nested = depth > 0;
        var map = Empty();
        while (true)
        {
            var key = NextToken(s, ref pos, out var keyIsBrace);
            if (key is null)
            {
                if (nested) throw new FormatException("unterminated block");
                return map;
            }
            if (keyIsBrace)
            {
                if (key == "}" && nested) return map;
                throw new FormatException("unexpected brace");
            }
            var val = NextToken(s, ref pos, out var valIsBrace);
            if (val is null) throw new FormatException("missing value");
            if (valIsBrace)
            {
                if (val != "{") throw new FormatException("unexpected brace");
                map[key] = ReadBlock(s, ref pos, depth + 1)!;
            }
            else map[key] = val;
        }
    }

    // Returns null at end of input. Unquoted braces are returned with isBrace = true.
    private static string? NextToken(string s, ref int pos, out bool isBrace)
    {
        isBrace = false;
        while (pos < s.Length)
        {
            var c = s[pos];
            if (char.IsWhiteSpace(c)) { pos++; continue; }
            if (c == '/' && pos + 1 < s.Length && s[pos + 1] == '/')
            {
                while (pos < s.Length && s[pos] != '\n') pos++;
                continue;
            }
            break;
        }
        if (pos >= s.Length) return null;
        if (s[pos] is '{' or '}') { isBrace = true; return s[pos++].ToString(); }
        if (s[pos] != '"') throw new FormatException("unquoted token");
        pos++;
        var sb = new StringBuilder();
        while (pos < s.Length)
        {
            var c = s[pos++];
            if (c == '"') return sb.ToString();
            if (c == '\\' && pos < s.Length)
            {
                var n = s[pos++];
                sb.Append(n switch { 'n' => '\n', 't' => '\t', '\\' => '\\', '"' => '"', _ => n });
            }
            else sb.Append(c);
        }
        throw new FormatException("unterminated string");
    }
}

public sealed record SteamApp(string AppId, string InstallFolder, long? SizeOnDisk, DateTime? LastPlayedUtc);

/// <summary>Installed Steam games read from libraryfolders.vdf and appmanifest_*.acf. Result is computed once.</summary>
public sealed partial class SteamLibrary
{
    private readonly Func<string?> _steamRoot;
    private readonly Func<string, string?> _readText;
    private readonly Func<string, DriveType?> _driveType;
    private readonly Func<string, bool> _dirExists;
    private readonly Lazy<IReadOnlyDictionary<string, SteamApp>> _apps;

    public SteamLibrary(Func<string?> steamRoot, Func<string, string?> readText,
        Func<string, DriveType?> driveType, Func<string, bool> dirExists)
    {
        _steamRoot = steamRoot;
        _readText = readText;
        _driveType = driveType;
        _dirExists = dirExists;
        _apps = new Lazy<IReadOnlyDictionary<string, SteamApp>>(Load);
    }

    public IReadOnlyDictionary<string, SteamApp> Apps() => _apps.Value;

    public static string? SteamAppIdOf(UninstallKeyRef key)
    {
        var name = key.SubKeyPath[(key.SubKeyPath.LastIndexOf('\\') + 1)..];
        var m = SteamKeyName().Match(name);
        return m.Success ? m.Groups[1].Value : null;
    }

    [GeneratedRegex(@"^Steam App ([0-9]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex SteamKeyName();

    private IReadOnlyDictionary<string, SteamApp> Load()
    {
        var result = new Dictionary<string, SteamApp>(StringComparer.Ordinal);
        try
        {
            LoadInto(result);
        }
        catch (Exception)
        {
            // Injected delegates may throw anything; keep what was found so Lazy never caches an exception.
        }
        return result;
    }

    private void LoadInto(Dictionary<string, SteamApp> result)
    {
        {
            var root = _steamRoot();
            if (string.IsNullOrWhiteSpace(root)) return;
            var text = _readText(Path.Combine(root, "steamapps", "libraryfolders.vdf"));
            if (text is null) return;
            if (!Vdf.Parse(text).TryGetValue("libraryfolders", out var lf) || lf is not IReadOnlyDictionary<string, object> libs)
                return;

            foreach (var entry in libs.Values)
            {
                try
                {
                    var (path, ids) = ReadLibraryEntry(entry);
                    if (string.IsNullOrWhiteSpace(path) || _driveType(path) != DriveType.Fixed || !_dirExists(path)) continue;
                    foreach (var id in ids)
                    {
                        if (result.ContainsKey(id)) continue;
                        try
                        {
                            var app = ReadManifest(path, id);
                            if (app is not null) result[id] = app;
                        }
                        catch (Exception) { /* skip this manifest */ }
                    }
                }
                catch (Exception) { /* skip this library */ }
            }
        }
    }

    // New format: block with "path" and "apps"; legacy format: the value is the path itself (no app list).
    private static (string? Path, IReadOnlyList<string> Ids) ReadLibraryEntry(object entry)
    {
        if (entry is string legacy) return (legacy, []);
        if (entry is not IReadOnlyDictionary<string, object> block) return (null, []);
        var path = block.TryGetValue("path", out var p) ? p as string : null;
        var ids = block.TryGetValue("apps", out var a) && a is IReadOnlyDictionary<string, object> apps
            ? apps.Keys.Where(k => k.Length > 0 && k.All(char.IsAsciiDigit)).ToList()
            : [];
        return (path, ids);
    }

    private SteamApp? ReadManifest(string libraryPath, string id)
    {
        var text = _readText(Path.Combine(libraryPath, "steamapps", $"appmanifest_{id}.acf"));
        if (text is null) return null;
        if (!Vdf.Parse(text).TryGetValue("AppState", out var st) || st is not IReadOnlyDictionary<string, object> state)
            return null;
        if (state.TryGetValue("appid", out var a) && a is string appid && appid != id) return null;
        if (!state.TryGetValue("installdir", out var d) || d is not string dir || !IsPlainFolderName(dir)) return null;

        long? size = state.TryGetValue("SizeOnDisk", out var s) && s is string ss
            && long.TryParse(ss, NumberStyles.None, CultureInfo.InvariantCulture, out var sz) ? sz : null;
        DateTime? played = null;
        if (state.TryGetValue("LastPlayed", out var lp) && lp is string ls
            && long.TryParse(ls, NumberStyles.None, CultureInfo.InvariantCulture, out var secs)
            && secs > 0 && secs <= 253402300799L)
            played = DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime;

        var common = Path.GetFullPath(Path.Combine(libraryPath, "steamapps", "common"));
        var folder = Path.GetFullPath(Path.Combine(common, dir));
        if (!string.Equals(Path.GetDirectoryName(folder), common.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return null;
        return new SteamApp(id, Path.Combine(libraryPath, "steamapps", "common", dir), size, played);
    }

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    // installdir must be one folder name: no separators, no "..", no rooted path.
    private static bool IsPlainFolderName(string name) =>
        name.Length > 0 && name.Trim('.', ' ').Length > 0 && !name.EndsWith('.') && !name.EndsWith(' ')
        && !ReservedNames.Contains(name.Split('.')[0].TrimEnd(' ')) && name.IndexOfAny(['\\', '/', ':']) < 0
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
}
