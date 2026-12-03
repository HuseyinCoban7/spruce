using System.Security.AccessControl;
using System.Security.Principal;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Hosting;

/// <summary>R20: the elevated copy's WebView2 profile is a fresh folder only Administrators and SYSTEM can use.</summary>
public class WebViewDataFolderTests : IDisposable
{
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);

    private readonly TempTree _t = new();

    public void Dispose() => _t.Dispose();

    private static void AssertAdminOnly(DirectorySecurity sec)
    {
        Assert.True(sec.AreAccessRulesProtected); // nothing inherited from the user-writable data folder
        var rules = sec.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        Assert.Equal(2, rules.Count);
        Assert.Equal(new[] { Admins.Value, LocalSystem.Value }.Order(), rules.Select(r => r.IdentityReference.Value).Order());
        Assert.All(rules, r =>
        {
            Assert.Equal(AccessControlType.Allow, r.AccessControlType);
            Assert.Equal(FileSystemRights.FullControl, r.FileSystemRights);
            Assert.Equal(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, r.InheritanceFlags);
            Assert.False(r.IsInherited);
        });
    }

    [Fact]
    public void AdminOnlySecurity_ProtectedAdministratorsAndSystemOnly() => AssertAdminOnly(WebViewDataFolder.AdminOnlySecurity());

    [Fact]
    public void CreateAdminProfile_FreshFolderEachTime_WithThatDacl_ThenRemoved()
    {
        var data = Path.Combine(_t.Root, "PCCleaner");
        Directory.CreateDirectory(data);

        var a = WebViewDataFolder.CreateAdminProfile(data);
        var b = WebViewDataFolder.CreateAdminProfile(data);

        Assert.NotEqual(a, b);
        Assert.Equal(data, Path.GetDirectoryName(a));
        Assert.Matches(@"^WebView2-admin-[0-9a-f]{32}$", Path.GetFileName(a));
        AssertAdminOnly(new DirectoryInfo(a).GetAccessControl());

        // The test runs unelevated: as the folders' owner it lets itself in, the way Administrators already are.
        GrantMe(a);
        GrantMe(b);
        File.WriteAllText(Path.Combine(a, "Local State"), "{}");
        Directory.CreateDirectory(Path.Combine(b, "Default"));
        Assert.True(WebViewDataFolder.RemoveAdminProfile(a));
        Assert.True(WebViewDataFolder.RemoveAdminProfile(b));
        Assert.False(Directory.Exists(a));
        Assert.False(Directory.Exists(b));
    }

    private static void GrantMe(string dir)
    {
        var info = new DirectoryInfo(dir);
        var sec = info.GetAccessControl();
        sec.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        info.SetAccessControl(sec);
    }

    [Fact]
    public void RemoveAdminProfile_OnlyItsOwnKindOfFolder()
    {
        var data = Path.Combine(_t.Root, "PCCleaner");
        var other = Path.Combine(data, "WebView2");
        Directory.CreateDirectory(other);
        Assert.False(WebViewDataFolder.RemoveAdminProfile(other));
        Assert.True(Directory.Exists(other));
    }
}
