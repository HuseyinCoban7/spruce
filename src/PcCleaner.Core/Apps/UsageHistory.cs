using System.Runtime.InteropServices;
using Microsoft.Win32;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Apps;

public interface IUsageSource
{
    /// <summary>Full exe path (case-insensitive) to last run time (UTC).</summary>
    IReadOnlyDictionary<string, DateTime> LastRunByPath();

    /// <summary>
    /// App user model id (case-insensitive) to last run time (UTC): runs Windows recorded under an app's id instead of a path,
    /// e.g. "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" (a Store app: package family, '!', app) or "Chrome".
    /// </summary>
    IReadOnlyDictionary<string, DateTime> LastByAumid();
}

/// <summary>
/// Last-run times from HKCU UserAssist (read-only). Names are ROT13; FILETIME sits at offset 60 of the value. A name is a path
/// (possibly under a known folder's id, e.g. a taskbar pin under User Pinned), a shortcut (its target counts) or an app id. A
/// program's app id counts for the exe of the Start menu or taskbar shortcut that carries it. Read once per instance.
/// </summary>
public sealed class UserAssistReader : IUsageSource
{
    private const string RootPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist";
    private const string ExeGuid = "{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}";
    private const string LnkGuid = "{F4E57C4B-2036-45F0-A9AB-443BCFE33D9F}";
    private const int MinLength = 68;
    private const int FileTimeOffset = 60;
    private const int MaxAppIdLength = 128;

    /// <summary>At most this many shortcuts are opened to find app ids (a few hundred is usual).</summary>
    private const int MaxShortcuts = 2000;

    private readonly Func<RegistryKey?> _openRoot;
    private readonly IShortcutReader _shortcuts;
    private readonly IReadOnlyDictionary<Guid, string> _knownFolders;
    private readonly Func<string, IEnumerable<string>> _shortcutFiles;
    private readonly Lazy<(Dictionary<string, DateTime> ByPath, Dictionary<string, DateTime> ByAumid)> _read;

    public UserAssistReader(IShortcutReader shortcuts)
        : this(() => Registry.CurrentUser.OpenSubKey(RootPath, writable: false), shortcuts, KnownFolders.Load(), ShortcutFiles) { }

    /// <param name="shortcutFiles">The .lnk files in a folder and below it.</param>
    internal UserAssistReader(Func<RegistryKey?> openUserAssistRoot, IShortcutReader shortcuts, IReadOnlyDictionary<Guid, string> knownFolders,
        Func<string, IEnumerable<string>> shortcutFiles)
    {
        _openRoot = openUserAssistRoot;
        _shortcuts = shortcuts;
        _knownFolders = knownFolders;
        _shortcutFiles = shortcutFiles;
        _read = new(Read);
    }

    /// <summary>The known folders whose ids prefix UserAssist names.</summary>
    internal static IReadOnlyList<Guid> KnownFolderIds => KnownFolders.Ids;

    public IReadOnlyDictionary<string, DateTime> LastRunByPath() => _read.Value.ByPath;

    public IReadOnlyDictionary<string, DateTime> LastByAumid() => _read.Value.ByAumid;

    private (Dictionary<string, DateTime> ByPath, Dictionary<string, DateTime> ByAumid) Read()
    {
        var byPath = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var byAumid = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = _openRoot();
            if (root is null) return (byPath, byAumid);
            foreach (var guid in new[] { ExeGuid, LnkGuid })
            {
                using var count = root.OpenSubKey(guid + @"\Count");
                if (count is null) continue;
                foreach (var name in count.GetValueNames())
                {
                    if (count.GetValue(name) is not byte[] { Length: >= MinLength } data) continue;
                    var ft = BitConverter.ToInt64(data, FileTimeOffset);
                    if (ft <= 0) continue;
                    DateTime when;
                    try { when = DateTime.FromFileTimeUtc(ft); } catch (ArgumentOutOfRangeException) { continue; }

                    var plain = Rot13(name);
                    if (IsAppId(plain))
                    {
                        Keep(byAumid, plain, when);
                        continue;
                    }
                    var path = Expand(plain);
                    if (path is null) continue;
                    if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) path = _shortcuts.TargetOf(path);
                    if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) continue;
                    Keep(byPath, path, when);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }

        if (byAumid.Count > 0)
            foreach (var (appId, target) in ShortcutTargets(byAumid))
                Keep(byPath, target, byAumid[appId]);
        return (byPath, byAumid);
    }

    private static void Keep(Dictionary<string, DateTime> map, string key, DateTime when)
    {
        if (!map.TryGetValue(key, out var old) || when > old) map[key] = when;
    }

    /// <summary>
    /// An app user model id: no path, URL or space ("Chrome", "Valve.Steam.Client", "Fam_abc!App"). "UEME_…" names are
    /// UserAssist's own counters.
    /// </summary>
    private static bool IsAppId(string name) =>
        name.Length is > 0 and <= MaxAppIdLength && name.IndexOfAny(['\\', '/', ':', ' ']) < 0
        && !name.StartsWith("UEME_", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The exe started by the shortcut carrying each wanted app id. Start menu shortcuts (the user's, then everyone's) come
    /// before taskbar pins; the first shortcut with an id and a target wins. Unreadable folders and shortcuts are skipped.
    /// </summary>
    private Dictionary<string, string> ShortcutTargets(IReadOnlyDictionary<string, DateTime> wanted)
    {
        var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var opened = 0;
        foreach (var id in new[] { KnownFolders.Programs, KnownFolders.CommonPrograms, KnownFolders.UserPinned })
        {
            if (!_knownFolders.TryGetValue(id, out var folder)) continue;
            try
            {
                foreach (var lnk in _shortcutFiles(folder))
                {
                    if (++opened > MaxShortcuts) return targets;
                    if (_shortcuts.AppIdOf(lnk) is not { } appId || !wanted.ContainsKey(appId) || targets.ContainsKey(appId)) continue;
                    if (_shortcuts.TargetOf(lnk) is { } target && Path.IsPathFullyQualified(target)) targets[appId] = target;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return targets;
    }

    /// <summary>The .lnk files in the folder and four levels below it; links are not followed, unreadable folders skipped.</summary>
    private static IEnumerable<string> ShortcutFiles(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.lnk", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = 4,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            })
            : [];

    private string? Expand(string name)
    {
        if (name.Length > 38 && name[0] == '{' && name[37] == '}' && name[38] == '\\')
        {
            if (!Guid.TryParse(name.AsSpan(0, 38), out var g) || !_knownFolders.TryGetValue(g, out var folder)) return null;
            return Path.Combine(folder, name[39..]);
        }
        return name;
    }

    private static string Rot13(string s)
    {
        var chars = s.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (c is >= 'a' and <= 'z') chars[i] = (char)('a' + (c - 'a' + 13) % 26);
            else if (c is >= 'A' and <= 'Z') chars[i] = (char)('A' + (c - 'A' + 13) % 26);
        }
        return new string(chars);
    }

    private static class KnownFolders
    {
        public static readonly Guid UserPinned = Guid.Parse("9E3995AB-1F9C-4F13-B827-48B24B6C7174");
        public static readonly Guid Programs = Guid.Parse("A77F5D77-2E2B-44C3-A6A2-ABA601054A51");
        public static readonly Guid CommonPrograms = Guid.Parse("0139D44E-6AFE-49F2-8690-3DAFCAE6FFB8");

        // ProgramFilesX64 is what UserAssist writes for 64-bit Program Files; ProgramFiles covers 32-bit hosts.
        public static readonly Guid[] Ids =
        [
            Guid.Parse("905E63B6-C1BF-494E-B29C-65B732D3D21A"), // ProgramFiles
            Guid.Parse("6D809377-6AF0-444B-8957-A3773F02200E"), // ProgramFilesX64
            Guid.Parse("7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E"), // ProgramFilesX86
            Guid.Parse("1AC14E77-02E7-4E5D-B744-2EB1AE5198B7"), // System
            Guid.Parse("D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27"), // SystemX86
            Guid.Parse("F38BF404-1D43-42F2-9305-67DE0B28FC23"), // Windows
            Guid.Parse("F1B32785-6FBA-4FCF-9D55-7B8E7F157091"), // LocalAppData
            Guid.Parse("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D"), // RoamingAppData
            Guid.Parse("5CD7AEE2-2219-4A67-B85D-6C9CE15660CB"), // UserProgramFiles
            Guid.Parse("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"), // Desktop
            Guid.Parse("5E6C858F-0E22-4760-9AFE-EA3317B67173"), // Profile
            UserPinned,      // %APPDATA%\Microsoft\Internet Explorer\Quick Launch\User Pinned (taskbar pins)
            Programs,        // the user's Start menu programs
            CommonPrograms,  // everyone's Start menu programs
        ];

        public static IReadOnlyDictionary<Guid, string> Load()
        {
            var map = new Dictionary<Guid, string>();
            foreach (var id in Ids)
            {
                var g = id;
                if (SHGetKnownFolderPath(ref g, 0, IntPtr.Zero, out var p) != 0) continue;
                try { if (Marshal.PtrToStringUni(p) is { Length: > 0 } s) map[id] = s; }
                finally { Marshal.FreeCoTaskMem(p); }
            }
            return map;
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);
    }
}

/// <summary>Last-run times from the Prefetch folder: "NAME.EXE-1A2B3C4D.pf" maps to "NAME.EXE" at the file's last write time.</summary>
public sealed class PrefetchReader(string prefetchDir)
{
    public IReadOnlyDictionary<string, DateTime> LastRunByExeName()
    {
        var map = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var f in new DirectoryInfo(prefetchDir).EnumerateFiles("*.pf"))
            {
                var stem = Path.GetFileNameWithoutExtension(f.Name);
                var dash = stem.LastIndexOf('-');
                if (dash <= 0) continue;
                var exe = stem[..dash].ToUpperInvariant();
                var when = f.LastWriteTimeUtc;
                if (!map.TryGetValue(exe, out var old) || when > old) map[exe] = when;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return map;
    }
}

/// <summary>
/// The newest known use of an app across its sources: UserAssist runs of its exes, Prefetch (elevated only), its Store
/// package family's app ids and an extra date such as Steam's LastPlayed. A run of an exe that is no longer there is
/// ignored. A date ahead of the clock (skew or a forged value) counts as now (R35): dropping it could make a program that
/// is in use look unused.
/// </summary>
public sealed class LastUsedResolver
{
    private readonly PrefetchReader? _prefetch;
    private readonly Func<string, bool> _exists;
    private readonly DateTime _now;
    // Both sources are expensive (registry walk with one COM call per .lnk; folder enumeration): read once per resolver.
    private readonly Lazy<IReadOnlyDictionary<string, DateTime>> _ua;
    private readonly Lazy<IReadOnlyDictionary<string, DateTime>> _pf;
    private readonly Lazy<Dictionary<string, DateTime>> _families;

    /// <param name="fileExists">Whether an exe is still there; default <see cref="File.Exists(string?)"/>.</param>
    /// <param name="utcNow">The clock dates are checked against; default <see cref="DateTime.UtcNow"/>.</param>
    public LastUsedResolver(IUsageSource userAssist, PrefetchReader? prefetch, Func<string, bool>? fileExists = null, Func<DateTime>? utcNow = null)
    {
        _prefetch = prefetch;
        _exists = fileExists ?? File.Exists;
        _now = (utcNow ?? (() => DateTime.UtcNow))();
        _ua = new(userAssist.LastRunByPath);
        _pf = new(() => prefetch?.LastRunByExeName() ?? new Dictionary<string, DateTime>());
        _families = new(() => Families(userAssist.LastByAumid()));
    }

    /// <summary>
    /// The newest of <paramref name="extra"/> and the known runs of the exes at/under the install folder that still exist;
    /// null when nothing is known.
    /// </summary>
    public DateTime? Resolve(string? installFolder, IReadOnlyList<string> exePaths, DateTime? extra = null)
    {
        DateTime? best = null;
        void Take(DateTime? d)
        {
            if (d is not { } v) return;
            if (v > _now) v = _now;
            if (best is null || v > best) best = v;
        }

        Take(extra);
        if (string.IsNullOrWhiteSpace(installFolder)) return best;
        foreach (var e in exePaths)
        {
            string own;
            try
            {
                if (!PathUtil.IsSameOrUnder(e, installFolder)) continue;
                own = PathUtil.Normalize(e);
            }
            catch (ArgumentException) { continue; }

            DateTime? run = _ua.Value.TryGetValue(own, out var u) ? u : null;
            DateTime? fetched = _prefetch is not null && _pf.Value.TryGetValue(Path.GetFileName(own).ToUpperInvariant(), out var p) ? p : null;
            if (run is null && fetched is null) continue;
            // A run of an exe that is gone from the folder says nothing about the program installed there now.
            if (!_exists(own)) continue;
            Take(run);
            Take(fetched);
        }
        return best;
    }

    /// <summary>The newest run of any app of the Store package family ("&lt;family&gt;!&lt;app&gt;"); null when none is known.</summary>
    public DateTime? ForPackageFamily(string? familyName) =>
        !string.IsNullOrWhiteSpace(familyName) && _families.Value.TryGetValue(familyName, out var d) ? d : null;

    private Dictionary<string, DateTime> Families(IReadOnlyDictionary<string, DateTime> byAumid)
    {
        var families = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var (aumid, when) in byAumid)
        {
            var bang = aumid.IndexOf('!');
            if (bang <= 0) continue;
            var family = aumid[..bang];
            var at = when > _now ? _now : when;
            if (!families.TryGetValue(family, out var old) || at > old) families[family] = at;
        }
        return families;
    }
}
