using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Apps;

/// <summary>Where an app's icon is read from: an icon resource (<paramref name="Index"/>, negative = resource id) or a package PNG.</summary>
public sealed record IconSource(string Path, int Index, bool IsPackageImage);

/// <summary>Reads icons from files without ever running them (spec §6.4).</summary>
public interface IIconExtractor
{
    /// <summary>A <paramref name="size"/>×<paramref name="size"/> PNG; null when the source cannot be read. Never throws.</summary>
    byte[]? ExtractPng(IconSource source, int size);
}

/// <summary>Picks the icon source of an app (spec §6.4). A wrong icon is worse than the initial letter, so doubtful picks yield null.</summary>
public static partial class IconSources
{
    private static readonly string[] IconExtensions = [".exe", ".dll", ".ico"];
    private static readonly string[] NonAppExePrefixes = ["unins", "uninstall", "update", "updater", "crash", "helper", "setup"];

    [GeneratedRegex(@"^[A-Za-z]:\\")]
    private static partial Regex LocalDrivePath();

    [GeneratedRegex(@"[\p{L}\p{Nd}]+")]
    private static partial Regex Word();

    /// <summary>
    /// <c>"C:\P\a.exe",0</c> → (C:\P\a.exe, 0). Null for a relative path, msiexec.exe (MSI's own icon) or a file that holds no icon.
    /// </summary>
    public static IconSource? ParseDisplayIcon(string? raw, Func<string, string> expandEnv)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        // A path can hold no quote, so every quote is decoration ("C:\a.exe",0 and "C:\a.exe,0" alike).
        var s = raw.Replace("\"", "").Trim();
        var index = 0;
        var comma = s.LastIndexOf(',');
        if (comma >= 0 && int.TryParse(s[(comma + 1)..].Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                CultureInfo.InvariantCulture, out var n))
            (s, index) = (s[..comma].Trim(), n);
        var path = expandEnv(s).Trim();
        if (path.Length == 0 || !Path.IsPathFullyQualified(path)) return null;
        if (Path.GetFileName(path).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (!IconExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) return null;
        return new IconSource(path, index, false);
    }

    /// <summary>The first exe named after a 3+ letter word of <paramref name="displayName"/>; uninstallers, updaters and helpers never.</summary>
    public static string? PickExe(string displayName, IReadOnlyList<string> exePaths)
    {
        var words = Word().Matches(displayName).Select(m => m.Value).Where(w => w.Length >= 3).ToList();
        if (words.Count == 0) return null;
        foreach (var exe in exePaths)
        {
            var name = Path.GetFileNameWithoutExtension(exe);
            if (NonAppExePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))) continue;
            if (words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))) return exe;
        }
        return null;
    }

    /// <summary>
    /// The Start-menu logo of a Store package: the first application's <c>Square44x44Logo</c>, else the package <c>Logo</c>; the
    /// variant on disk closest to 48 px. Null when the manifest cannot be read or no variant exists.
    /// </summary>
    public static string? PickStoreLogo(string installedLocation, Func<string, string?> readText, Func<string, IEnumerable<string>> listFiles)
    {
        XElement root;
        try
        {
            var text = readText(Path.Combine(installedLocation, "AppxManifest.xml"));
            if (string.IsNullOrWhiteSpace(text)) return null;
            root = XDocument.Parse(text).Root!;
        }
        catch (Exception) { return null; } // no read permission is normal: no icon

        // Local names only: the elements live in several (versioned) manifest namespaces.
        var square = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "Application")
            ?.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements")
            ?.Attributes().FirstOrDefault(a => a.Name.LocalName == "Square44x44Logo")?.Value;
        var logo = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Properties")
            ?.Elements().FirstOrDefault(e => e.Name.LocalName == "Logo")?.Value;

        foreach (var value in new[] { square, logo })
            if (Variant(installedLocation, value, listFiles) is { } hit) return hit;
        return null;
    }

    private static string? Variant(string installedLocation, string? value, Func<string, IEnumerable<string>> listFiles)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var rel = value.Trim().Replace('/', '\\');
        if (Path.IsPathRooted(rel) || rel.Split('\\').Any(part => part == "..")) return null;
        var dir = Path.GetDirectoryName(Path.Combine(installedLocation, rel))!;
        var stem = Path.GetFileNameWithoutExtension(rel);
        var ext = Path.GetExtension(rel);

        List<string> files;
        try { files = listFiles(dir).ToList(); }
        catch (Exception) { return null; }

        string? plain = null;
        var candidates = new List<(string Path, int? Target, int? Scale, bool Unplated)>();
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            if (!name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) continue;
            var bare = name[..^ext.Length];
            if (bare.Equals(stem, StringComparison.OrdinalIgnoreCase)) { plain = file; continue; }
            if (!bare.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase)) continue;
            if (Qualifiers(bare[(stem.Length + 1)..]) is { } q) candidates.Add((file, q.Target, q.Scale, q.Unplated));
        }

        var target = candidates.Where(c => c.Target is >= 32 and <= 64)
            .OrderBy(c => Math.Abs(c.Target!.Value - 48)).ThenByDescending(c => c.Unplated).ThenByDescending(c => c.Target)
            .FirstOrDefault();
        if (target.Path is not null) return target.Path;
        var scale = candidates.Where(c => c.Target is null && c.Scale is not null).OrderByDescending(c => c.Scale).FirstOrDefault();
        return scale.Path ?? plain;
    }

    /// <summary>
    /// "targetsize-48_altform-unplated" → (48, null, true). Null for any other qualifier (high contrast, light theme, ...), whose
    /// image is drawn for another background.
    /// </summary>
    private static (int? Target, int? Scale, bool Unplated)? Qualifiers(string text)
    {
        int? target = null, scale = null;
        var unplated = false;
        foreach (var q in text.Split('_'))
        {
            if (q.Equals("altform-unplated", StringComparison.OrdinalIgnoreCase)) unplated = true;
            else if (Number(q, "targetsize-") is { } t) target = t;
            else if (Number(q, "scale-") is { } s) scale = s;
            else return null;
        }
        return (target, scale, unplated);
    }

    private static int? Number(string q, string prefix) =>
        q.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && int.TryParse(q.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>
    /// Classic program: its DisplayIcon, else (none, or <paramref name="exists"/> says its file is gone) a matching exe (index 0).
    /// Store app: its package logo.
    /// </summary>
    public static IconSource? For(AppRecord app, Func<string, string> expandEnv, Func<string, string?> readText,
                                  Func<string, IEnumerable<string>> listFiles, Func<string, bool>? exists = null)
    {
        if (app.Kind == AppKind.Store)
            return string.IsNullOrWhiteSpace(app.Package?.InstalledLocation)
                   || PickStoreLogo(app.Package.InstalledLocation, readText, listFiles) is not { } logo
                ? null
                : new IconSource(logo, 0, true);
        if (ParseDisplayIcon(app.Entry?.DisplayIcon, expandEnv) is { } shown && (exists?.Invoke(shown.Path) ?? true)) return shown;
        return PickExe(app.Name, app.ExePaths) is { } exe ? new IconSource(exe, 0, false) : null;
    }

    /// <summary>A fully qualified <c>X:\…</c> path on a fixed local disk: no UNC, <c>\\?\</c>, mapped network or removable drive.</summary>
    public static bool IsReadableLocal(string path, Func<string, DriveType?> driveType)
    {
        try
        {
            return LocalDrivePath().IsMatch(path) && Path.IsPathFullyQualified(path) && driveType(Path.GetPathRoot(path)!) == DriveType.Fixed;
        }
        catch (Exception) { return false; }
    }
}

/// <summary>
/// The icons of the listed apps as PNG data URIs, cached in <c>&lt;data&gt;\IkonOnbellegi</c> (shared by the normal and the
/// elevated copy). A source that cannot be read leaves a <c>.none</c> marker honoured for 7 days, never by the elevated copy (it
/// can read more). Cache files not written for 90 days are deleted on every call. A null <paramref name="cacheDir"/> (the
/// elevated copy does not trust the folder, spec §2.5 F3) keeps nothing: icons are read every time, nothing is written or pruned.
/// </summary>
public sealed class AppIconService(
    string? cacheDir, IIconExtractor extractor, Func<bool> isElevated, Func<DateTime> clock, Func<string, DriveType?> driveType,
    Func<string, string> expandEnv, Func<string, string?> readText, Func<string, IEnumerable<string>> listFiles,
    Func<string, (long Length, DateTime LastWriteUtc)?> fileInfo)
{
    public const int IconSize = 64;
    private const long MaxSourceBytes = 64L * 1024 * 1024;
    private static readonly TimeSpan NoneMarkerLife = TimeSpan.FromDays(7);
    private static readonly TimeSpan CacheLife = TimeSpan.FromDays(90);
    private static readonly TimeSpan TempLife = TimeSpan.FromDays(1);

    private readonly object _gate = new();

    /// <summary>App id → <c>data:image/png;base64,…</c>, only for the apps whose icon was found. Never throws for a single app.</summary>
    public IReadOnlyDictionary<string, string> GetDataUris(IReadOnlyList<AppRecord> apps)
    {
        lock (_gate)
        {
            var now = clock();
            bool elevated;
            try { elevated = isElevated(); }
            catch (Exception) { elevated = false; }
            if (cacheDir is not null)
            {
                try { Directory.CreateDirectory(cacheDir); }
                catch (Exception) { /* no cache: icons are still extracted, only not kept */ }
            }

            var icons = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var app in apps)
            {
                try
                {
                    if (Png(app, now, elevated) is { } png) icons[app.Id] = "data:image/png;base64," + Convert.ToBase64String(png);
                }
                catch (Exception) { /* this app keeps its initial letter */ }
            }
            if (cacheDir is not null) Prune(cacheDir, now);
            return icons;
        }
    }

    private byte[]? Png(AppRecord app, DateTime now, bool elevated)
    {
        // Nothing off a fixed local disk is ever touched: not the package folder, its manifest or its assets either.
        if (app.Kind == AppKind.Store && (app.Package?.InstalledLocation is not { } location || !Local(location))) return null;
        // A DisplayIcon left behind by an older version falls back to the exe; a non-local one is not even looked up (rejected below).
        var source = IconSources.For(app, expandEnv, p => Local(p) ? readText(p) : null, d => Local(d) ? listFiles(d) : [],
            p => !Local(p) || fileInfo(p) is not null);
        if (source is null || !IconSources.IsReadableLocal(source.Path, driveType)) return null;
        if (fileInfo(source.Path) is not { } info || (!IsMappedModule(source) && info.Length > MaxSourceBytes)) return null;

        if (cacheDir is null)
        {
            var fresh = extractor.ExtractPng(source, IconSize);
            return fresh is { Length: > 0 } ? fresh : null;
        }

        var key = Key(source, info.LastWriteUtc);
        var pngPath = Path.Combine(cacheDir, key + ".png");
        var nonePath = Path.Combine(cacheDir, key + ".none");
        if (TryRead(pngPath) is { Length: > 0 } cached)
        {
            // An icon still in use is never pruned as old.
            try { File.SetLastWriteTimeUtc(pngPath, now); }
            catch (Exception) { }
            return cached;
        }
        if (!elevated && File.Exists(nonePath) && now - File.GetLastWriteTimeUtc(nonePath) < NoneMarkerLife) return null;

        var png = extractor.ExtractPng(source, IconSize);
        if (png is not { Length: > 0 })
        {
            TryWrite(nonePath, [], now);
            return null;
        }
        if (TryWrite(pngPath, png, now)) TryDelete(nonePath);
        return png;
    }

    private bool Local(string path) => IconSources.IsReadableLocal(path, driveType);

    /// <summary>
    /// An exe / dll is mapped as a data module and only its icon resources are read, so its size does not matter. Every other
    /// source is an image decoded whole into memory and is capped at <see cref="MaxSourceBytes"/>.
    /// </summary>
    private static bool IsMappedModule(IconSource source) =>
        !source.IsPackageImage && Path.GetExtension(source.Path) is var ext
        && (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase));

    private static string Key(IconSource source, DateTime lastWriteUtc)
    {
        var text = source.Path.ToLowerInvariant() + "|" + source.Index.ToString(CultureInfo.InvariantCulture) + "|"
                   + lastWriteUtc.Ticks.ToString(CultureInfo.InvariantCulture);
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    private static byte[]? TryRead(string path)
    {
        try { return File.Exists(path) ? File.ReadAllBytes(path) : null; }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// Writes through a temp file, so the other copy of the app never reads a half-written icon. The temp file has a fresh
    /// random name and must be new: nothing planted in advance is ever written through.
    /// </summary>
    private static bool TryWrite(string path, byte[] bytes, DateTime now)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(bytes);
                stream.Flush();
                File.SetLastWriteTimeUtc(stream.SafeFileHandle, now);
            }
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception)
        {
            TryDelete(temp);
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception) { }
    }

    /// <summary>
    /// Deletes old cache files (spec §2.5 F3): never when the cache folder itself is a link; each entry is opened without
    /// following links, deleted through that handle and only when it is a plain file whose final path lies directly in the
    /// cache folder (the folder is held open, so it cannot be swapped meanwhile). Links and folders are left alone.
    /// </summary>
    private static void Prune(string dir, DateTime now)
    {
        using var folder = NoFollowFs.OpenPinnedDirectory(dir, out _);
        if (folder.IsInvalid || NoFollowFs.Attributes(folder) is not { } folderAttrs
            || (folderAttrs & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory
            || NoFollowFs.FinalPath(folder) is not { } folderFinal)
            return;

        List<string> files;
        try { files = Directory.EnumerateFiles(dir).ToList(); }
        catch (Exception) { return; }
        foreach (var file in files)
        {
            var ext = Path.GetExtension(file);
            // A .tmp file is left only by a crash between writing and moving it into place.
            TimeSpan? life = ext.Equals(".png", StringComparison.OrdinalIgnoreCase) || ext.Equals(".none", StringComparison.OrdinalIgnoreCase) ? CacheLife
                : ext.Equals(".tmp", StringComparison.OrdinalIgnoreCase) ? TempLife
                : null;
            if (life is null) continue;
            try
            {
                using var h = NoFollowFs.OpenForDelete(file, out _);
                if (h.IsInvalid) continue;
                if (NoFollowFs.Attributes(h) is not { } attrs || (attrs & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0) continue;
                if (NoFollowFs.FinalPath(h) is not { } final
                    || !string.Equals(Path.GetDirectoryName(final), folderFinal, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (NoFollowFs.LastWriteUtc(h) is { } written && now - written > life) NoFollowFs.DeleteByHandle(h);
            }
            catch (Exception) { }
        }
    }
}
