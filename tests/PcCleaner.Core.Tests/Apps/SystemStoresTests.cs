using Microsoft.Win32;
using PcCleaner.Core.Apps;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Apps;

public class SystemStoresTests : IDisposable
{
    private readonly TestRegistryKey _reg = new();
    public void Dispose() => _reg.Dispose();

    [Fact]
    public void WindowsTaskStore_ListsWithoutThrowing()
    {
        var store = new WindowsTaskStore();
        var list = store.List();
        Assert.NotNull(list);
        Assert.All(list, t =>
        {
            Assert.False(t.Path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase));
            Assert.False(string.IsNullOrWhiteSpace(t.ExePath));
        });
        Assert.Equal(list.Count, list.Distinct().Count());
        Assert.False(store.Exists(@"\PcCleanerTests-does-not-exist-" + Guid.NewGuid().ToString("N")));
    }

    [Fact]
    public void WindowsServiceStore_ListsWithoutThrowing()
    {
        var store = new WindowsServiceStore();
        var list = store.ListWin32();
        Assert.NotNull(list);
        Assert.All(list, s => Assert.False(string.IsNullOrWhiteSpace(s.Name)));
        Assert.False(store.Exists("PcCleanerTests-does-not-exist-" + Guid.NewGuid().ToString("N")));
        Assert.True(store.Exists("EventLog"));
        Assert.False(store.IsStopped("EventLog"));
        Assert.False(store.IsStopped("PcCleanerTests-does-not-exist-" + Guid.NewGuid().ToString("N")));
    }

    [Fact]
    public void WindowsRegistryAccess_ReadsAndCounts()
    {
        var acc = new WindowsRegistryAccess();
        using (var k = _reg.Key.CreateSubKey("A"))
        {
            k.SetValue("v", "hello");
            k.SetValue("n", 5, RegistryValueKind.DWord);
            k.CreateSubKey("Child").Dispose();
        }
        var path = _reg.Path + @"\A";
        var h = RegistryHive.CurrentUser;
        var v = RegistryView.Default;

        Assert.Equal(["Child"], acc.SubKeyNames(h, v, path));
        Assert.True(acc.KeyExists(h, v, path));
        Assert.False(acc.KeyExists(h, v, path + @"\Nope"));
        Assert.Equal((1, 2), acc.Counts(h, v, path));
        Assert.Equal((int.MaxValue, int.MaxValue), acc.Counts(h, v, path + @"\Nope"));
        Assert.Empty(acc.SubKeyNames(h, v, path + @"\Nope"));
        var r = acc.ReadValue(h, v, path, "v");
        Assert.Equal(("hello", RegistryValueKind.String), (r!.Value.Value, r.Value.Kind));
        Assert.Null(acc.ReadValue(h, v, path, "missing"));

        acc.DeleteValue(h, v, path, "v");
        Assert.Null(acc.ReadValue(h, v, path, "v"));
        acc.DeleteKeyTree(h, v, path);
        Assert.False(acc.KeyExists(h, v, path));
    }
}
