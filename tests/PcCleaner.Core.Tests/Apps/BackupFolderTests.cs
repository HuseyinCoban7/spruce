using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public class BackupFolderTests : IDisposable
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static readonly DateTime Now = new(2026, 11, 26, 14, 5, 9);
    private readonly TempTree _t = new();

    private readonly List<BackupFolder> _folders = [];

    public void Dispose()
    {
        foreach (var f in _folders) f.Dispose();
        _t.Dispose();
    }

    private BackupFolder Folder(string name = "Discord")
    {
        var f = BackupFolder.Create(_t.Root, name, Now);
        _folders.Add(f);
        return f;
    }

    private static string ReadUtf16(string file)
    {
        var bytes = File.ReadAllBytes(file);
        Assert.True(bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xFE, "UTF-16 LE BOM expected");
        return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
    }

    private static StartupValueRef Value(string name = "Discord", RegistryHive hive = RegistryHive.CurrentUser,
        RegistryView view = RegistryView.Registry64) => new(hive, view, Run, name, "cmd", null);

    [Fact]
    public void Create_SanitizesName()
    {
        var f = Folder("A/B:C*");

        Assert.Equal("20261126-140509-A_B_C_", Path.GetFileName(f.Path));
        Assert.True(Directory.Exists(f.Path));
        Assert.Equal(_t.Root, Path.GetDirectoryName(f.Path));
    }

    [Fact]
    public void Create_DotsAndSeparatorsNeverLeaveTheRoot()
    {
        var f = Folder(@"..\..\x");

        Assert.Equal(_t.Root, Path.GetDirectoryName(f.Path));
        Assert.StartsWith("20261126-140509-", Path.GetFileName(f.Path));
    }

    [Fact]
    public void Create_SameSecondTwice_DistinctFolders()
    {
        var a = Folder();
        var b = Folder();

        Assert.NotEqual(a.Path, b.Path);
        Assert.True(Directory.Exists(b.Path));
    }

    // R22: the normal copy keeps the plain folder (same user, nothing to gain): no pin, no sentinel.
    [Fact]
    public void Create_Normal_PlainFolder_NoSentinel_NotPinned()
    {
        var f = Folder();

        Assert.Empty(Directory.EnumerateFileSystemEntries(f.Path));
        Directory.Move(f.Path, f.Path + "-moved");
        Directory.Move(f.Path + "-moved", f.Path);
    }

    // ---------------- elevated copy (R18, R22) ----------------

    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Me = WindowsIdentity.GetCurrent().User!;

    /// <summary>The test runs unelevated: a protected DACL it can use and clean up, optionally refusing new files.</summary>
    private static DirectorySecurity TestSecurity(bool denyCreateFiles = false)
    {
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        sec.AddAccessRule(new FileSystemAccessRule(Me, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        if (denyCreateFiles)
            sec.AddAccessRule(new FileSystemAccessRule(Me, FileSystemRights.CreateFiles, AccessControlType.Deny));
        return sec;
    }

    private BackupFolder Elevated(string root, DirectorySecurity? sec = null, string name = "Discord")
    {
        var f = BackupFolder.CreateElevated(root, name, Now, sec ?? TestSecurity());
        _folders.Add(f);
        return f;
    }

    [Fact]
    public void ElevatedSecurity_AdminsAndSystemFull_UserReadOnly_OwnedByAdministrators()
    {
        var sec = BackupFolder.ElevatedSecurity(Me);

        Assert.True(sec.AreAccessRulesProtected);
        Assert.Equal(Admins, sec.GetOwner(typeof(SecurityIdentifier)));
        var rules = sec.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        Assert.Equal(3, rules.Count);
        Assert.All(rules, r =>
        {
            Assert.Equal(AccessControlType.Allow, r.AccessControlType);
            Assert.Equal(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, r.InheritanceFlags);
            Assert.Equal(PropagationFlags.None, r.PropagationFlags);
        });
        Assert.Equal(FileSystemRights.FullControl, rules.Single(r => r.IdentityReference.Equals(Admins)).FileSystemRights);
        Assert.Equal(FileSystemRights.FullControl, rules.Single(r => r.IdentityReference.Equals(LocalSystem)).FileSystemRights);
        // Listing, reading and opening in Explorer only: no file can be added, linked or changed by the user.
        var mine = rules.Single(r => r.IdentityReference.Equals(Me)).FileSystemRights;
        Assert.Equal(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize, mine | FileSystemRights.Synchronize);
    }

    // An unelevated token cannot make Administrators the owner: no folder is made at all.
    [UnelevatedFact]
    public void CreateElevated_RealSecurityUnelevated_Refused_NothingCreated()
    {
        Assert.ThrowsAny<IOException>(() => BackupFolder.CreateElevated(_t.Root, "Discord", Now, BackupFolder.ElevatedSecurity(Me)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_t.Root));
    }

    [Fact]
    public void CreateElevated_GetsTheGivenProtectedDacl()
    {
        var f = Elevated(_t.Root);

        var sec = new DirectoryInfo(f.Path).GetAccessControl();
        Assert.True(sec.AreAccessRulesProtected);
        var rule = Assert.Single(sec.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>());
        Assert.Equal(Me, rule.IdentityReference);
        Assert.False(rule.IsInherited);
    }

    // Exclusive create: a folder (or link) already there under the run's name is never written into.
    [Fact]
    public void CreateElevated_NameAlreadyThere_NeverReused()
    {
        var name = "20261126-140509-Discord";
        var planted = Path.Combine(_t.Root, name);
        Directory.CreateDirectory(planted);
        File.WriteAllText(Path.Combine(planted, "planted.txt"), "x");
        var privileged = Path.Combine(_t.Root, "privileged");
        Directory.CreateDirectory(privileged);
        _t.Junction(name + "-2", "privileged");

        var f = Elevated(_t.Root);

        Assert.Equal(name + "-3", Path.GetFileName(f.Path));
        Assert.Equal([Path.Combine(planted, "planted.txt")], Directory.GetFileSystemEntries(planted));
        Assert.Empty(Directory.EnumerateFileSystemEntries(privileged));
        f.WriteValue(Value(), RegistryValueKind.String, "x");
        Assert.Empty(Directory.EnumerateFileSystemEntries(privileged));
    }

    // R18: the run folder is new and empty, so same-user malware could turn it into a junction in place while reg.exe
    // writes there. It is opened without following links, pinned and kept non-empty by a sentinel for the whole run.
    [Fact]
    public void CreateElevated_RunFolderHeld_CannotBecomeJunction_UntilDisposed()
    {
        var target = Path.Combine(_t.Root, "privileged");
        Directory.CreateDirectory(target);
        var f = Elevated(_t.Root);

        Assert.Throws<System.ComponentModel.Win32Exception>(() => MountPoint.Set(f.Path, target));
        Assert.ThrowsAny<IOException>(() => Directory.Move(f.Path, f.Path + "-moved"));
        var sentinel = Assert.Single(Directory.GetFiles(f.Path));
        Assert.True(File.GetAttributes(sentinel).HasFlag(FileAttributes.Hidden));

        f.Dispose();
        Assert.Empty(Directory.EnumerateFileSystemEntries(f.Path));
        Directory.Delete(f.Path);
    }

    // Yedekler itself a link: the new folder would not lie in it.
    [Fact]
    public void CreateElevated_BackupsRootIsJunction_Refused()
    {
        var target = Path.Combine(_t.Root, "privileged");
        Directory.CreateDirectory(target);
        var link = _t.Junction("Yedekler", "privileged");

        Assert.ThrowsAny<IOException>(() => BackupFolder.CreateElevated(link, "Discord", Now, TestSecurity()));
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
    }

    [Fact]
    public void CreateElevated_SentinelCannotBePlanted_Refused_NoFolderLeft()
    {
        var root = Path.Combine(_t.Root, "Yedekler");
        Directory.CreateDirectory(root);

        Assert.ThrowsAny<IOException>(() => BackupFolder.CreateElevated(root, "Discord", Now, TestSecurity(denyCreateFiles: true)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    [Fact]
    public void WriteValue_FormatsRegSz()
    {
        var file = Folder().WriteValue(Value(), RegistryValueKind.String, "\"C:\\x\\Update.exe\" --start");

        var text = ReadUtf16(file);
        Assert.StartsWith("Windows Registry Editor Version 5.00\r\n", text);
        Assert.Contains(@"[HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run]", text);
        Assert.Contains("\"Discord\"=\"\\\"C:\\\\x\\\\Update.exe\\\" --start\"", text);
    }

    [Theory]
    [InlineData("Disc\rord")]
    [InlineData("Disc\nord")]
    [InlineData("Disc\0ord")]
    [InlineData("\n")]
    public void WriteValue_NameWithLineBreakOrNul_Throws_NoFile(string name)
    {
        // regedit cannot import such a name: a backup that cannot restore the value must fail, so nothing is deleted.
        var f = Folder();

        Assert.Throws<ArgumentException>(() => f.WriteValue(Value(name), RegistryValueKind.String, "cmd"));
        f.Dispose(); // releases the run's sentinel
        Assert.Empty(Directory.EnumerateFiles(f.Path));
    }

    [Fact]
    public void WriteValue_ExpandSzAndDword()
    {
        var f = Folder();

        var expand = ReadUtf16(f.WriteValue(Value("E"), RegistryValueKind.ExpandString, "%A%"));
        var dword = ReadUtf16(f.WriteValue(Value("D"), RegistryValueKind.DWord, 42));

        Assert.Contains("\"E\"=hex(2):25,00,41,00,25,00,00,00", expand);
        Assert.Contains("\"D\"=dword:0000002a", dword);
    }

    [Fact]
    public void WriteValue_OtherKinds_HexBytes()
    {
        var text = ReadUtf16(Folder().WriteValue(Value("B"), RegistryValueKind.Binary, new byte[] { 1, 0xAB }));

        Assert.Contains("\"B\"=hex(3):01,ab", text);
    }

    [Fact]
    public void WriteValue_Machine32BitView_UsesWow6432Node()
    {
        var text = ReadUtf16(Folder().WriteValue(Value(hive: RegistryHive.LocalMachine, view: RegistryView.Registry32),
            RegistryValueKind.String, "x"));

        Assert.Contains(@"[HKEY_LOCAL_MACHINE\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run]", text);
    }

    [Fact]
    public void Files_StayInsideTheFolder()
    {
        var f = Folder();

        var task = f.WriteTaskXml(@"\..\..\..\evil", "<Task/>");
        var value = f.WriteValue(Value(@"..\..\evil"), RegistryValueKind.String, "x");

        Assert.Equal(f.Path, Path.GetDirectoryName(task));
        Assert.Equal(f.Path, Path.GetDirectoryName(value));
        Assert.EndsWith(".xml", task);
        Assert.Equal("<Task/>", File.ReadAllText(task));
        Assert.NotEqual(task, value);
    }

    // A name planted in advance is never written through: the temp file has a fresh random name and must be new.
    [Fact]
    public void Add_PlantedFixedTempName_IsNotUsed()
    {
        var f = Folder();
        Directory.CreateDirectory(Path.Combine(f.Path, "manifest.json.tmp"));

        f.Add(new BackupManifestEntry("value", @"HKCU\Run\Discord", "001-value.reg"));
        f.Dispose();

        Assert.True(File.Exists(Path.Combine(f.Path, "manifest.json")));
        Assert.Equal(["manifest.json", "manifest.json.tmp"], Directory.EnumerateFileSystemEntries(f.Path).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Add_RewritesManifest()
    {
        var f = Folder();

        f.Add(new BackupManifestEntry("value", @"HKCU\Run\Discord", "001-value.reg"));
        f.Add(new BackupManifestEntry("task", @"\Discord", "002-task.xml"));

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f.Path, "manifest.json")));
        var entries = doc.RootElement.GetProperty("entries");
        Assert.Equal(2, entries.GetArrayLength());
        Assert.Equal(@"\Discord", entries[1].GetProperty("source").GetString());
    }

    [Fact]
    public void ExportKey_RealRegExe_HkcuTestKey()
    {
        using var key = new TestRegistryKey();
        key.Key.SetValue("Marker", "PcCleanerTestValue");
        var exporter = new RegExeExporter(Environment.GetFolderPath(Environment.SpecialFolder.Windows));

        var file = Folder().ExportKey(exporter, new RegKeyTarget(RegistryHive.CurrentUser, RegistryView.Registry64, key.Path));

        Assert.NotNull(file);
        Assert.True(new FileInfo(file).Length > 0);
        Assert.Contains("PcCleanerTestValue", File.ReadAllText(file));
    }

    [Fact]
    public void ExportKey_MissingKey_False()
    {
        using var key = new TestRegistryKey();
        var exporter = new RegExeExporter(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        var f = Folder();
        var missing = key.Path + @"\Missing";

        Assert.False(exporter.ExportKey(RegistryHive.CurrentUser, RegistryView.Registry64, missing, Path.Combine(f.Path, "x.reg")));
        Assert.Null(f.ExportKey(exporter, new RegKeyTarget(RegistryHive.CurrentUser, RegistryView.Registry64, missing)));
        Assert.Empty(Directory.EnumerateFiles(f.Path, "*.reg"));
    }

    [Fact]
    public void ExportKey_OtherHive_False()
    {
        var exporter = new RegExeExporter(Environment.GetFolderPath(Environment.SpecialFolder.Windows));

        Assert.False(exporter.ExportKey(RegistryHive.Users, RegistryView.Registry64, "x", Path.Combine(_t.Root, "x.reg")));
    }
}
