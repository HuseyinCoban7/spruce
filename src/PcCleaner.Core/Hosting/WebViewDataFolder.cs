using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Hosting;

public static partial class WebViewDataFolder
{
    private const string AdminPrefix = "WebView2-admin-";

    [GeneratedRegex(@"^WebView2-admin-[0-9a-f]{32}\z")]
    private static partial Regex AdminProfileName();

    /// <summary>The normal copy's WebView2 user-data folder.</summary>
    public static string Get(string dataDir) => Path.Combine(dataDir, "WebView2");

    /// <summary>
    /// Administrators and SYSTEM full control (this folder, its subfolders and files), nothing inherited from the
    /// user-writable data folder, no entry for the user, and BUILTIN\Administrators as the owner (R20, R21).
    /// </summary>
    public static DirectorySecurity AdminOnlySecurity()
    {
        var sec = new DirectorySecurity();
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        sec.SetOwner(admins);
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        foreach (var sid in new[] { admins, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
            sec.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        return sec;
    }

    /// <summary>A fresh <c>WebView2-admin-&lt;guid&gt;</c> name.</summary>
    internal static string NewAdminProfileName() => AdminPrefix + Guid.NewGuid().ToString("N");

    /// <summary>
    /// The elevated copy's WebView2 user-data folder (spec §2.5 F1/F3, R20): a fresh <c>WebView2-admin-&lt;guid&gt;</c> in
    /// <paramref name="dataDir"/>, created in one step with <see cref="AdminOnlySecurity"/> (the security descriptor is given
    /// to <c>CreateDirectory</c>, which fails if the name is already taken), so the user can neither plant a profile in it
    /// nor change it. Remove it with <see cref="RemoveAdminProfile"/> at exit. <see cref="IOException"/> when it cannot be made.
    /// </summary>
    public static string CreateAdminProfile(string dataDir) => CreateAdminProfile(dataDir, AdminOnlySecurity(), NewAdminProfileName);

    internal static string CreateAdminProfile(string dataDir, DirectorySecurity security, Func<string> newName)
    {
        var path = Path.Combine(Path.GetFullPath(dataDir), newName());
        var error = NoFollowFs.CreateDirectoryExclusive(path, security);
        if (error != 0) throw new IOException($"The browser profile folder could not be created (error {error})", error);
        return path;
    }

    /// <summary>
    /// Removes a folder made by <see cref="CreateAdminProfile(string)"/> (R21). <paramref name="releasePins"/> must release
    /// the handles that pin the data folder and this folder (so neither can be renamed or swapped for a link); it is called
    /// exactly once, after the contents are gone or the last of <paramref name="attempts"/> failed (with
    /// <paramref name="wait"/> in between: WebView2's processes may still be closing). The contents are deleted only while
    /// those pins are held, without following links (a link inside is deleted itself, never entered). After the release
    /// only the then empty folder is removed, never recursively. Any failure leaves the folder (admin-only: harmless).
    /// Any other folder name: nothing is deleted. True when the folder is gone.
    /// </summary>
    public static bool RemoveAdminProfile(string dir, Action releasePins, int attempts = 10, Action? wait = null)
    {
        var cleared = false;
        try
        {
            if (!AdminProfileName().IsMatch(Path.GetFileName(dir))) return false;
            for (var i = 0; i < attempts && !cleared; i++)
            {
                if (i > 0) wait?.Invoke();
                cleared = ClearAdminProfile(dir);
            }
        }
        finally
        {
            releasePins();
        }
        if (!cleared) return false;
        try { Directory.Delete(dir, recursive: false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return !Directory.Exists(dir);
    }

    /// <summary>Deletes everything inside <paramref name="dir"/> (which must be a plain folder); true when it is empty.</summary>
    internal static bool ClearAdminProfile(string dir)
    {
        var full = Path.GetFullPath(dir);
        using var pin = NoFollowFs.OpenPinnedDirectory(full, out _);
        return PlainFolderFinalPath(pin) is { } final && ClearInside(full, final);
    }

    private static string? PlainFolderFinalPath(SafeFileHandle h) =>
        !h.IsInvalid && NoFollowFs.Attributes(h) is { } a
        && (a & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory
            ? NoFollowFs.FinalPath(h) : null;

    /// <summary>
    /// <paramref name="dir"/> is pinned by the caller and really is <paramref name="dirFinal"/>. Each entry is opened without
    /// following links and must still lie directly in it. Files and links (whatever they point to) are deleted through
    /// that handle; a plain folder is pinned, emptied the same way, then deleted through its own handle.
    /// </summary>
    private static bool ClearInside(string dir, string dirFinal)
    {
        List<string> entries;
        try { entries = Directory.EnumerateFileSystemEntries(dir).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }

        var ok = true;
        foreach (var entry in entries)
        {
            using (var probe = NoFollowFs.OpenForDelete(entry, out var error))
            {
                if (probe.IsInvalid)
                {
                    ok &= NoFollowFs.IsNotFound(error);
                    continue;
                }
                if (!InDir(probe, dirFinal) || NoFollowFs.Attributes(probe) is not { } attrs)
                {
                    ok = false;
                    continue;
                }
                if ((attrs & FileAttributes.ReparsePoint) != 0 || (attrs & FileAttributes.Directory) == 0)
                {
                    ok &= NoFollowFs.DeleteByHandle(probe) == 0;
                    continue;
                }
            }

            // A plain folder: re-opened pinned (the probe shared delete, so it is closed first) and checked again.
            using var sub = NoFollowFs.OpenPinnedDirectory(entry, out _, delete: true);
            if (PlainFolderFinalPath(sub) is not { } subFinal
                || !string.Equals(Path.GetDirectoryName(subFinal), dirFinal, StringComparison.OrdinalIgnoreCase))
            {
                ok = false;
                continue;
            }
            ok &= ClearInside(entry, subFinal) && NoFollowFs.DeleteByHandle(sub) == 0;
        }
        return ok;
    }

    private static bool InDir(SafeFileHandle h, string dirFinal) =>
        NoFollowFs.FinalPath(h) is { } f && string.Equals(Path.GetDirectoryName(f), dirFinal, StringComparison.OrdinalIgnoreCase);
}
