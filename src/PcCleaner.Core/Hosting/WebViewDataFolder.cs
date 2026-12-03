using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;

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
    /// user-writable data folder, no entry for the user (R20).
    /// </summary>
    public static DirectorySecurity AdminOnlySecurity()
    {
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        foreach (var sid in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl, all,
                PropagationFlags.None, AccessControlType.Allow));
        return sec;
    }

    /// <summary>
    /// The elevated copy's WebView2 user-data folder (spec §2.5 F1/F3, R20): a fresh <c>WebView2-admin-&lt;guid&gt;</c> in
    /// <paramref name="dataDir"/>, created in one step with <see cref="AdminOnlySecurity"/> (the security descriptor is given
    /// to <c>CreateDirectory</c>), so the user can neither plant a profile in it nor change it. Remove it with
    /// <see cref="RemoveAdminProfile"/> at exit.
    /// </summary>
    public static string CreateAdminProfile(string dataDir)
    {
        var path = Path.Combine(Path.GetFullPath(dataDir), AdminPrefix + Guid.NewGuid().ToString("N"));
        new DirectoryInfo(path).Create(AdminOnlySecurity());
        return path;
    }

    /// <summary>
    /// Deletes a folder made by <see cref="CreateAdminProfile"/> with everything in it (links inside are removed, never
    /// followed). Any other folder name is left alone. True when it is gone; false when it is still there (e.g. the browser
    /// processes still hold files) or is not such a folder.
    /// </summary>
    public static bool RemoveAdminProfile(string dir)
    {
        if (!AdminProfileName().IsMatch(Path.GetFileName(dir))) return false;
        try { Directory.Delete(dir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return !Directory.Exists(dir);
    }
}
