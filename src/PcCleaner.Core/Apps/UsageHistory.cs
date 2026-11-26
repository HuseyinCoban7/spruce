using System.Runtime.InteropServices;
using Microsoft.Win32;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Apps;

public interface IUsageSource
{
    /// <summary>Full exe path (case-insensitive) to last run time (UTC).</summary>
    IReadOnlyDictionary<string, DateTime> LastRunByPath();
}

/// <summary>Last-run times from HKCU UserAssist (read-only). Names are ROT13; FILETIME sits at offset 60 of the value.</summary>
public sealed class UserAssistReader : IUsageSource
{
    private const string RootPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist";
    private const string ExeGuid = "{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}";
    private const string LnkGuid = "{F4E57C4B-2036-45F0-A9AB-443BCFE33D9F}";
    private const int MinLength = 68;
    private const int FileTimeOffset = 60;

    private readonly Func<RegistryKey?> _openRoot;
    private readonly IShortcutReader _shortcuts;
    private readonly IReadOnlyDictionary<Guid, string> _knownFolders;

    public UserAssistReader(IShortcutReader shortcuts)
        : this(() => Registry.CurrentUser.OpenSubKey(RootPath, writable: false), shortcuts, KnownFolders.Load()) { }

    internal UserAssistReader(Func<RegistryKey?> openUserAssistRoot, IShortcutReader shortcuts, IReadOnlyDictionary<Guid, string> knownFolders)
    {
        _openRoot = openUserAssistRoot;
        _shortcuts = shortcuts;
        _knownFolders = knownFolders;
    }

    public IReadOnlyDictionary<string, DateTime> LastRunByPath()
    {
        var result = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = _openRoot();
            if (root is null) return result;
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

                    var path = Expand(Rot13(name));
                    if (path is null) continue;
                    if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) path = _shortcuts.TargetOf(path);
                    if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) continue;
                    if (!result.TryGetValue(path, out var old) || when > old) result[path] = when;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return result;
    }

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
        // ProgramFilesX64 is what UserAssist writes for 64-bit Program Files; ProgramFiles covers 32-bit hosts.
        private static readonly Guid[] Ids =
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

public sealed class LastUsedResolver(IUsageSource userAssist, PrefetchReader? prefetch)
{
    // Both sources are expensive (registry walk with one COM call per .lnk; folder enumeration): read once per resolver.
    private readonly Lazy<IReadOnlyDictionary<string, DateTime>> _ua = new(userAssist.LastRunByPath);
    private readonly Lazy<IReadOnlyDictionary<string, DateTime>> _pf =
        new(() => prefetch?.LastRunByExeName() ?? new Dictionary<string, DateTime>());

    /// <summary>Newest known run of any exe at/under the install folder; null when nothing is known.</summary>
    public DateTime? Resolve(string? installFolder, IReadOnlyList<string> exePaths)
    {
        if (string.IsNullOrWhiteSpace(installFolder)) return null;
        var own = new List<string>();
        foreach (var e in exePaths)
        {
            try { if (PathUtil.IsSameOrUnder(e, installFolder)) own.Add(PathUtil.Normalize(e)); }
            catch (ArgumentException) { }
        }
        if (own.Count == 0) return null;

        DateTime? best = null;
        void Take(DateTime d) { if (best is null || d > best) best = d; }

        var ua = _ua.Value;
        foreach (var e in own)
            if (ua.TryGetValue(e, out var d)) Take(d);

        if (prefetch is not null)
        {
            var pf = _pf.Value;
            foreach (var e in own)
                if (pf.TryGetValue(Path.GetFileName(e).ToUpperInvariant(), out var d)) Take(d);
        }
        return best;
    }
}
