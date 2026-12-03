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

    // R18: the run folder is new and empty, so same-user malware could turn it into a junction in place while reg.exe
    // writes there. It is opened without following links, pinned and kept non-empty by a sentinel for the whole run.
    [Fact]
    public void Create_RunFolderHeld_CannotBecomeJunction_UntilDisposed()
    {
        var target = Path.Combine(_t.Root, "privileged");
        Directory.CreateDirectory(target);
        var f = Folder();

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
    public void Create_BackupsRootIsJunction_Refused()
    {
        var target = Path.Combine(_t.Root, "privileged");
        Directory.CreateDirectory(target);
        var link = _t.Junction("Yedekler", "privileged");

        Assert.ThrowsAny<IOException>(() => BackupFolder.Create(link, "Discord", Now));
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
    }

    [Fact]
    public void Create_SentinelCannotBePlanted_Refused()
    {
        var root = Path.Combine(_t.Root, "Yedekler");
        Directory.CreateDirectory(root);
        // Run folders inherit the deny: nothing can be created inside them.
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var info = new DirectoryInfo(root);
        var sec = info.GetAccessControl();
        var rule = new System.Security.AccessControl.FileSystemAccessRule(user, System.Security.AccessControl.FileSystemRights.CreateFiles,
            System.Security.AccessControl.InheritanceFlags.ContainerInherit, System.Security.AccessControl.PropagationFlags.InheritOnly,
            System.Security.AccessControl.AccessControlType.Deny);
        sec.AddAccessRule(rule);
        info.SetAccessControl(sec);
        try
        {
            Assert.ThrowsAny<IOException>(() => BackupFolder.Create(root, "Discord", Now));
        }
        finally
        {
            sec.RemoveAccessRule(rule);
            info.SetAccessControl(sec);
        }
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
