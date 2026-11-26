using System.Security;
using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public class UninstallInventoryTests : IDisposable
{
    private readonly TestRegistryKey _root = new();
    private readonly RegistryKey _uninstall;

    public UninstallInventoryTests() => _uninstall = _root.Key.CreateSubKey("Uninstall");

    public void Dispose()
    {
        _uninstall.Dispose();
        _root.Dispose();
    }

    private string BasePath => _root.Path + @"\Uninstall";

    private static bool RealExists(UninstallKeyRef k)
    {
        using var b = RegistryKey.OpenBaseKey(k.Hive, k.View);
        using var s = b.OpenSubKey(k.SubKeyPath);
        return s is not null;
    }

    private RegistryUninstallInventory Inv(Func<UninstallKeyRef, bool>? exists = null) =>
        new([(() => _root.Key.OpenSubKey("Uninstall"), RegistryHive.CurrentUser, RegistryView.Default, BasePath)],
            exists ?? RealExists);

    private RegistryKey Sub(string name, string displayName = "App")
    {
        var k = _uninstall.CreateSubKey(name);
        if (displayName.Length > 0) k.SetValue("DisplayName", displayName);
        return k;
    }

    [Fact]
    public void Read_ParsesFields()
    {
        using (var k = Sub("Discord", "Discord"))
        {
            k.SetValue("Publisher", "Discord Inc.");
            k.SetValue("InstallDate", "20250312");
            k.SetValue("EstimatedSize", 1024, RegistryValueKind.DWord);
            k.SetValue("UninstallString", @"""C:\x\Update.exe"" --uninstall");
        }

        var e = Assert.Single(Inv().Read());

        Assert.Equal("Discord", e.DisplayName);
        Assert.Equal("Discord Inc.", e.Publisher);
        Assert.Equal(new DateTime(2025, 3, 12), e.InstallDate);
        Assert.Equal(1_048_576L, e.EstimatedSizeBytes);
        Assert.Equal(InstallScope.User, e.Scope);
        Assert.EndsWith(@"\Discord", e.Key.SubKeyPath);
        Assert.Equal(RegistryHive.CurrentUser, e.Key.Hive);
        Assert.False(e.IsMsi);
    }

    [Fact]
    public void Read_HidesSystemComponentParentAndUpdates()
    {
        using (var a = Sub("A")) a.SetValue("SystemComponent", 1, RegistryValueKind.DWord);
        using (var b = Sub("B")) b.SetValue("ParentKeyName", "X");
        using (var c = Sub("C")) c.SetValue("ReleaseType", "Security Update");

        Assert.Empty(Inv().Read());
    }

    [Fact]
    public void Read_MsiDetected()
    {
        const string guid = "{11111111-2222-3333-4444-555555555555}";
        using (var a = Sub(guid)) a.SetValue("WindowsInstaller", 1, RegistryValueKind.DWord);
        using (var b = Sub("Other")) b.SetValue("UninstallString", "MsiExec.exe /I" + guid);

        var list = Inv().Read();

        var byKey = list.ToDictionary(e => e.Key.SubKeyPath.Split((char)92).Last());
        Assert.True(byKey[guid].IsMsi);
        Assert.Equal(guid, byKey[guid].MsiProductCode);
        Assert.True(byKey["Other"].IsMsi);
        Assert.Equal(guid, byKey["Other"].MsiProductCode);
    }

    [Fact]
    public void Read_NoInstallDate_UsesKeyLastWriteTime()
    {
        Sub("NoDate").Dispose();

        var e = Assert.Single(Inv().Read());

        Assert.NotNull(e.InstallDate);
        Assert.InRange((e.InstallDate!.Value - DateTime.Today).TotalDays, -1.01, 1.01);
    }

    [Fact]
    public void Read_UnreadableSource_SkippedNotThrown()
    {
        var inv = new RegistryUninstallInventory(
            [(() => throw new SecurityException("denied"), RegistryHive.LocalMachine, RegistryView.Registry64, "x")],
            _ => true);

        Assert.Empty(inv.Read());
    }

    [Fact]
    public void Exists_TrueForPresent_FalseAfterDelete()
    {
        Sub("Gone").Dispose();
        var inv = Inv();
        var key = Assert.Single(inv.Read()).Key;

        Assert.True(inv.Exists(key));
        _uninstall.DeleteSubKeyTree("Gone");
        Assert.False(inv.Exists(key));
    }

    [Fact]
    public void Exists_ErrorCountsAsPresent()
    {
        var inv = Inv(_ => throw new SecurityException("denied"));

        Assert.True(inv.Exists(new UninstallKeyRef(RegistryHive.CurrentUser, RegistryView.Default, "Whatever")));
    }
}
