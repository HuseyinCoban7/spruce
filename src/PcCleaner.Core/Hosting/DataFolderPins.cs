using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Hosting;

/// <summary>
/// The probes behind <see cref="DataDirectory.IsTrusted"/> for the elevated copy (spec §2.5 F3). Each folder is opened once
/// without following links and without <c>FILE_SHARE_DELETE</c>, and both answers are read through that handle. The handle
/// stays open until this object is disposed (the session), so a checked folder can be neither renamed nor deleted, and so
/// cannot be swapped for a link after the check.
/// </summary>
public sealed class DataFolderPins : IDisposable
{
    private const uint FILE_LIST_DIRECTORY = 0x0001;
    private const uint FILE_READ_ATTRIBUTES = 0x0080;
    private const uint READ_CONTROL = 0x00020000;
    private const uint SYNCHRONIZE = 0x00100000;
    private const uint FILE_SHARE_READ = 0x1;
    private const uint FILE_SHARE_WRITE = 0x2;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private const int SE_FILE_OBJECT = 1;
    private const uint OWNER_SECURITY_INFORMATION = 0x1;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("advapi32.dll")]
    private static extern uint GetSecurityInfo(SafeFileHandle handle, int objectType, uint securityInfo, out IntPtr ppsidOwner,
        IntPtr ppsidGroup, IntPtr ppDacl, IntPtr ppSacl, out IntPtr ppSecurityDescriptor);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private sealed record Probe(SafeFileHandle? Handle, bool NotPlainFolder, string? Owner);

    private readonly Dictionary<string, Probe> _probes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True unless <paramref name="dir"/> opens as a plain folder: a link, a file, or a folder that cannot be opened.</summary>
    public bool IsReparse(string dir) => Get(dir).NotPlainFolder;

    /// <summary>The folder owner's SID (<c>S-1-…</c>), or null when it cannot be read.</summary>
    public string? OwnerSid(string dir) => Get(dir).Owner;

    private Probe Get(string dir)
    {
        var full = Path.GetFullPath(dir);
        lock (_probes)
        {
            if (_probes.TryGetValue(full, out var known)) return known;
            var h = CreateFileW(NoFollowFs.ToExtended(full), FILE_LIST_DIRECTORY | FILE_READ_ATTRIBUTES | READ_CONTROL | SYNCHRONIZE,
                FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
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

    private static string? Owner(SafeFileHandle h)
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
            foreach (var p in _probes.Values) p.Handle?.Dispose();
            _probes.Clear();
        }
    }
}
