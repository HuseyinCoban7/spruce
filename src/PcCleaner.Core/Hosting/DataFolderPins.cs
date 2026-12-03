using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Hosting;

/// <summary>
/// The probes behind <see cref="DataDirectory.IsTrusted"/> for the elevated copy (spec §2.5 F3). Each folder is opened once
/// without following links and without <c>FILE_SHARE_DELETE</c> (<see cref="NoFollowFs.OpenPinnedDirectory"/>), and both
/// answers are read through that handle. The handle stays open until this object is disposed (the session), so a checked
/// folder can be neither renamed nor deleted, and so cannot be swapped for a link after the check. <see cref="Seal"/> also
/// keeps it non-empty (R18), so it cannot be turned into a link in place either.
/// </summary>
public sealed class DataFolderPins : IDisposable
{
    private const int SE_FILE_OBJECT = 1;
    private const uint OWNER_SECURITY_INFORMATION = 0x1;

    [DllImport("advapi32.dll")]
    private static extern uint GetSecurityInfo(SafeFileHandle handle, int objectType, uint securityInfo, out IntPtr ppsidOwner,
        IntPtr ppsidGroup, IntPtr ppDacl, IntPtr ppSacl, out IntPtr ppSecurityDescriptor);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private sealed record Probe(SafeFileHandle? Handle, bool NotPlainFolder, string? Owner);

    private readonly Dictionary<string, Probe> _probes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileStream> _sentinels = [];

    /// <summary>True unless <paramref name="dir"/> opens as a plain folder: a link, a file, or a folder that cannot be opened.</summary>
    public bool IsReparse(string dir) => Get(dir).NotPlainFolder;

    /// <summary>The folder owner's SID (<c>S-1-…</c>), or null when it cannot be read.</summary>
    public string? OwnerSid(string dir) => Get(dir).Owner;

    /// <summary>
    /// Plants a <see cref="FolderSentinel"/> in the pinned folder and holds it until disposed. False when the folder is not a
    /// plain folder or the sentinel cannot be planted: the folder must then not be used.
    /// </summary>
    public bool Seal(string dir)
    {
        var probe = Get(dir);
        if (probe.Handle is null || probe.NotPlainFolder) return false;
        if (FolderSentinel.Plant(probe.Handle, Path.GetFullPath(dir)) is not { } sentinel) return false;
        lock (_probes) _sentinels.Add(sentinel);
        return true;
    }

    private Probe Get(string dir)
    {
        var full = Path.GetFullPath(dir);
        lock (_probes)
        {
            if (_probes.TryGetValue(full, out var known)) return known;
            var h = NoFollowFs.OpenPinnedDirectory(full, out _, readControl: true);
            Probe probe;
            if (h.IsInvalid)
            {
                h.Dispose();
                probe = new Probe(null, true, null);
            }
            else
            {
                var attrs = NoFollowFs.Attributes(h);
                var plain = attrs is { } a && (a & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory;
                probe = new Probe(h, !plain, Owner(h));
            }
            _probes[full] = probe;
            return probe;
        }
    }

    /// <summary>The owner SID (<c>S-1-…</c>) of the object behind <paramref name="h"/> (opened with <c>READ_CONTROL</c>), or null.</summary>
    internal static string? Owner(SafeFileHandle h)
    {
        if (GetSecurityInfo(h, SE_FILE_OBJECT, OWNER_SECURITY_INFORMATION, out var owner, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out var sd) != 0)
            return null;
        try { return owner == IntPtr.Zero ? null : new SecurityIdentifier(owner).Value; }
        finally { LocalFree(sd); }
    }

    public void Dispose()
    {
        lock (_probes)
        {
            foreach (var s in _sentinels) s.Dispose();
            _sentinels.Clear();
            foreach (var p in _probes.Values) p.Handle?.Dispose();
            _probes.Clear();
        }
    }
}
