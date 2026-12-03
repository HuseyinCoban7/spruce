using Windows.ApplicationModel;
using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Tests.Apps;

public class StorePackagesTests
{
    [Fact]
    public void List_ExcludesFrameworks()
    {
        var list = new WinRtStorePackages().List();

        Assert.All(list, p =>
        {
            Assert.False(p.FamilyName.StartsWith("Microsoft.VCLibs", StringComparison.OrdinalIgnoreCase));
            Assert.False(p.FamilyName.StartsWith("Microsoft.NET.Native", StringComparison.OrdinalIgnoreCase));
            Assert.False(string.IsNullOrWhiteSpace(p.DisplayName));
        });
    }

    [Fact]
    public void IsFamilyInstalled_UnknownFamily_False_InstalledFamily_True()
    {
        var store = new WinRtStorePackages();

        Assert.False(store.IsFamilyInstalled("PcCleanerTests.NoSuchPackage_" + Guid.NewGuid().ToString("N")[..13]));
        if (store.List().FirstOrDefault() is { } installed) Assert.True(store.IsFamilyInstalled(installed.FamilyName));
    }

    [Fact]
    public void IsFamilyInstalled_Unreadable_CountsAsInstalled() => Assert.True(new WinRtStorePackages().IsFamilyInstalled(""));

    [Fact]
    public async Task WaitOnly_StopWaiting_EndsTheWaitButNotTheOperation()
    {
        // "Beklemeyi bırak" must not cancel a Store removal: the deployment runs on, only the wait ends.
        var operation = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();

        var waiting = WinRtStorePackages.WaitOnly(operation.Task, stop.Token);
        stop.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(operation.Task.IsCompleted);
        operation.SetResult(7);
        Assert.Equal(7, await operation.Task);
    }

    [Fact]
    public void DeveloperSigned_OnlyDeveloperKind_UnreadableIsFalse()
    {
        Assert.True(WinRtStorePackages.DeveloperSigned(() => PackageSignatureKind.Developer));
        Assert.False(WinRtStorePackages.DeveloperSigned(() => PackageSignatureKind.Store));
        Assert.False(WinRtStorePackages.DeveloperSigned(() => PackageSignatureKind.Enterprise));
        // Unreadable: never merged into another row.
        Assert.False(WinRtStorePackages.DeveloperSigned(() => throw new InvalidOperationException("unreadable")));
    }

    [Fact]
    public void ExternalPath_EmptyOrUnreadableIsNull()
    {
        Assert.Equal(@"C:\Program Files\Notepad++", WinRtStorePackages.ExternalPath(() => @"C:\Program Files\Notepad++"));
        Assert.Null(WinRtStorePackages.ExternalPath(() => ""));
        Assert.Null(WinRtStorePackages.ExternalPath(() => "  "));
        Assert.Null(WinRtStorePackages.ExternalPath(() => null));
        // Older Windows without the API, or an unreadable package.
        Assert.Null(WinRtStorePackages.ExternalPath(() => throw new InvalidCastException("no such interface")));
    }

    [Fact]
    public async Task WaitOnly_OperationEnds_ReturnsItsResult()
    {
        using var stop = new CancellationTokenSource();
        Assert.Equal(3, await WinRtStorePackages.WaitOnly(Task.FromResult(3), stop.Token));
    }
}
