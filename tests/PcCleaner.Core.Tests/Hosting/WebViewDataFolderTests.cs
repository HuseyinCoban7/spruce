using System.Security.AccessControl;
using System.Security.Principal;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Hosting;

/// <summary>
/// R20/R36: the elevated copy's WebView2 profile is a fresh folder owned by Administrators, with Administrators, SYSTEM and
/// the account itself (WebView2 runs its browser process de-elevated, as that account) and nothing inherited. R21: it is
/// emptied without following links while the data-folder pins are held, and only the empty folder is removed after they
/// are released.
/// </summary>
public class WebViewDataFolderTests : IDisposable
{
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Me = WindowsIdentity.GetCurrent().User!;

    private readonly TempTree _t = new();

    public void Dispose() => _t.Dispose();

    private string Data()
    {
        var data = Path.Combine(_t.Root, "PCCleaner");
        Directory.CreateDirectory(data);
        return data;
    }

    /// <summary>A profile-named plain folder (the test runs unelevated, so not one owned by Administrators).</summary>
    private string Profile()
    {
        var dir = Path.Combine(Data(), "WebView2-admin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static List<FileSystemAccessRule> Rules(DirectorySecurity sec) =>
        sec.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();

    private static void AssertProfileRules(DirectorySecurity sec, SecurityIdentifier user)
    {
        Assert.True(sec.AreAccessRulesProtected); // nothing inherited from the user-writable data folder
        var rules = Rules(sec);
        Assert.Equal(3, rules.Count);
        Assert.Equal(new[] { Admins.Value, LocalSystem.Value, user.Value }.Order(), rules.Select(r => r.IdentityReference.Value).Order());
        Assert.All(rules, r =>
        {
            Assert.Equal(AccessControlType.Allow, r.AccessControlType);
            Assert.Equal(FileSystemRights.FullControl, r.FileSystemRights);
            Assert.Equal(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, r.InheritanceFlags);
            Assert.False(r.IsInherited);
        });
    }

    // R36: WebView2 starts its browser process de-elevated (Medium IL, Administrators deny-only) even from an elevated host.
    // Without an entry for the account itself that browser cannot use the folder ("Veri dizini oluşturulamadı", then
    // E_UNEXPECTED), so the elevated window never opened.
    [Fact]
    public void ProfileSecurity_ProtectedAdministratorsSystemAndTheBrowsersAccount_OwnedByAdministrators()
    {
        var user = new SecurityIdentifier("S-1-5-21-1-2-3-1001");
        var sec = WebViewDataFolder.ProfileSecurity(user);
        AssertProfileRules(sec, user);
        Assert.Equal(Admins, sec.GetOwner(typeof(SecurityIdentifier)));
    }

    // The descriptor goes to CreateDirectory itself: an unelevated token cannot make Administrators the owner, so no folder
    // is made at all (never one with the user's default rights).
    [UnelevatedFact]
    public void CreateAdminProfile_Unelevated_Refused_NothingCreated()
    {
        var data = Data();
        Assert.ThrowsAny<IOException>(() => WebViewDataFolder.CreateAdminProfile(data));
        Assert.Empty(Directory.EnumerateFileSystemEntries(data));
    }

    [Fact]
    public void CreateAdminProfile_FreshFolderEachTime_WithTheGivenDacl()
    {
        var data = Data();
        // The profile rules with the test's own account as owner (it runs unelevated and could not set Administrators).
        var sec = WebViewDataFolder.ProfileSecurity(Me);
        sec.SetOwner(Me);

        var a = WebViewDataFolder.CreateAdminProfile(data, sec, () => "WebView2-admin-" + Guid.NewGuid().ToString("N"));
        var b = WebViewDataFolder.CreateAdminProfile(data, sec, () => "WebView2-admin-" + Guid.NewGuid().ToString("N"));

        Assert.NotEqual(a, b);
        Assert.Equal(data, Path.GetDirectoryName(a));
        Assert.Matches(@"^WebView2-admin-[0-9a-f]{32}$", WebViewDataFolder.NewAdminProfileName());
        Assert.NotEqual(WebViewDataFolder.NewAdminProfileName(), WebViewDataFolder.NewAdminProfileName());
        AssertProfileRules(new DirectoryInfo(a).GetAccessControl(), Me);
        // The account can use what it gets: a browser running as it creates and writes files there.
        var nested = Path.Combine(a, "EBWebView", "Default", "Local State");
        Directory.CreateDirectory(Path.GetDirectoryName(nested)!);
        File.WriteAllText(nested, "{}");
        Assert.Equal("{}", File.ReadAllText(nested));
    }

    // Exclusive create: a folder already there under the new name (planted, or a link) is never taken over.
    [Fact]
    public void CreateAdminProfile_NameAlreadyThere_Refused_LeftAlone()
    {
        var data = Data();
        var name = "WebView2-admin-" + Guid.NewGuid().ToString("N");
        var planted = Path.Combine(data, name);
        Directory.CreateDirectory(planted);
        File.WriteAllText(Path.Combine(planted, "Local State"), "{}");
        var sec = WebViewDataFolder.ProfileSecurity(Me);
        sec.SetOwner(Me);

        Assert.ThrowsAny<IOException>(() => WebViewDataFolder.CreateAdminProfile(data, sec, () => name));
        Assert.Single(Directory.GetFiles(planted));
        Assert.DoesNotContain(Rules(new DirectoryInfo(planted).GetAccessControl()), r => !r.IsInherited);
    }

    [Fact]
    public void RemoveAdminProfile_EmptiesThenRemoves_ReleasingPinsInBetween()
    {
        var dir = Profile();
        File.WriteAllText(Path.Combine(dir, "Local State"), "{}");
        Directory.CreateDirectory(Path.Combine(dir, "Default", "Cache"));
        var ro = Path.Combine(dir, "Default", "Cache", "data_0");
        File.WriteAllText(ro, "x");
        File.SetAttributes(ro, FileAttributes.ReadOnly);
        var releasedWhenEmpty = new List<bool>();

        var removed = WebViewDataFolder.RemoveAdminProfile(dir, () => releasedWhenEmpty.Add(!Directory.EnumerateFileSystemEntries(dir).Any()));

        Assert.True(removed);
        Assert.Equal([true], releasedWhenEmpty);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public void RemoveAdminProfile_JunctionInside_RemovedAsLink_TargetSurvives()
    {
        var dir = Profile();
        var outside = _t.File(@"outside\keep.txt", 10);
        var rel = Path.GetRelativePath(_t.Root, dir);
        Directory.CreateDirectory(Path.Combine(dir, "Default"));
        _t.Junction(Path.Combine(rel, "link"), "outside");
        _t.Junction(Path.Combine(rel, "Default", "deeper"), "outside");

        Assert.True(WebViewDataFolder.RemoveAdminProfile(dir, () => { }));

        Assert.False(Directory.Exists(dir));
        Assert.True(File.Exists(outside));
    }

    // After the pins are released the user could plant a new tree under the profile's name: only an empty folder is removed.
    [Fact]
    public void RemoveAdminProfile_NothingDeletedAfterThePinsAreReleased()
    {
        var dir = Profile();
        File.WriteAllText(Path.Combine(dir, "Local State"), "{}");
        var planted = Path.Combine(dir, "planted", "x.txt");

        var removed = WebViewDataFolder.RemoveAdminProfile(dir, () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(planted)!);
            File.WriteAllText(planted, "x");
        });

        Assert.False(removed);
        Assert.True(File.Exists(planted));
    }

    // WebView2's processes may still hold files: every retry happens while the real pins are held (the profile cannot be
    // renamed away meanwhile), and the pins are released only after the last one.
    [Fact]
    public void RemoveAdminProfile_LockedFile_RetriedWhilePinned()
    {
        var data = Data();
        var dir = Profile();
        var locked = Path.Combine(dir, "Default", "History");
        Directory.CreateDirectory(Path.GetDirectoryName(locked)!);
        var stream = new FileStream(locked, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var pins = new DataFolderPins();
        Assert.False(pins.IsReparse(data));
        Assert.False(pins.IsReparse(dir));
        var waits = 0;
        var released = false;

        var removed = WebViewDataFolder.RemoveAdminProfile(dir, () => { pins.Dispose(); released = true; }, attempts: 5, wait: () =>
        {
            Assert.False(released);
            Assert.ThrowsAny<IOException>(() => Directory.Move(dir, dir + "-moved"));
            if (++waits == 2) stream.Dispose();
        });

        Assert.True(removed);
        Assert.Equal(2, waits);
        Assert.True(released);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public void RemoveAdminProfile_StillLocked_FolderLeft_PinsReleasedOnce()
    {
        var dir = Profile();
        var locked = Path.Combine(dir, "Local State");
        using var stream = new FileStream(locked, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var releases = 0;
        var waits = 0;

        Assert.False(WebViewDataFolder.RemoveAdminProfile(dir, () => releases++, attempts: 3, wait: () => waits++));

        Assert.Equal(1, releases);
        Assert.Equal(2, waits);
        Assert.True(File.Exists(locked));
    }

    [Fact]
    public void RemoveAdminProfile_OnlyItsOwnKindOfFolder()
    {
        var other = Path.Combine(Data(), "WebView2");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "Local State"), "{}");
        var releases = 0;

        Assert.False(WebViewDataFolder.RemoveAdminProfile(other, () => releases++));
        Assert.Equal(1, releases);
        Assert.True(File.Exists(Path.Combine(other, "Local State")));
    }
}
