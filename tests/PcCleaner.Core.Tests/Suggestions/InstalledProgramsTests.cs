using System.Security;
using Microsoft.Win32;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Tests.Suggestions;

public class InstalledProgramsTests
{
    [Fact]
    public void RegistryInstalledPrograms_ListsSomething()
    {
        var l = new RegistryInstalledPrograms().List();
        Assert.NotEmpty(l);
        Assert.All(l, p => Assert.False(string.IsNullOrWhiteSpace(p.DisplayName)));
        Assert.All(l, p => Assert.False(p.InstallLocation?.StartsWith('"') ?? false));
    }

    [Fact]
    public void RegistryInstalledPrograms_HiveThatThrows_FailsTheWholeInventory()
    {
        // R17 / R22: a hive that cannot be read (as opposed to a missing key) means the inventory is incomplete.
        var inv = new RegistryInstalledPrograms([() => null, () => throw new SecurityException("denied")]);

        Assert.Throws<InstalledProgramsUnavailableException>(() => inv.List());
    }

    [Fact]
    public void RegistryInstalledPrograms_MissingKeys_AreEmptyNotFailed()
    {
        var inv = new RegistryInstalledPrograms(new Func<RegistryKey?>[] { () => null, () => null });

        Assert.Empty(inv.List());
    }
}
