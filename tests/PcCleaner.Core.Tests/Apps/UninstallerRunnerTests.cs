using Microsoft.Win32;
using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Tests.Apps;

public class UninstallerRunnerTests
{
    private static readonly UninstallKeyRef Key = new(RegistryHive.LocalMachine, RegistryView.Default, @"SOFTWARE\x");
    private const string Exe = @"C:\Prog\unins000.exe";

    private sealed class FakeJob(int? exit, bool throwOnWait = false) : IJobHandle
    {
        public Task<int?> WaitForEmptyAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (throwOnWait) throw new OperationCanceledException();
            return Task.FromResult(exit);
        }
        public void Dispose() { }
    }

    private sealed class FakeLauncher(Func<IJobHandle> start) : IProcessLauncher
    {
        public int Starts;
        public string? LastExe, LastArgs;
        public IJobHandle Start(string exePath, string arguments)
        {
            Starts++; LastExe = exePath; LastArgs = arguments;
            return start();
        }
    }

    private sealed class FakeInventory(Func<int, bool> existsAt) : IUninstallInventory
    {
        public int Calls;
        public IReadOnlyList<UninstallEntry> Read() => [];
        public bool Exists(UninstallKeyRef key) => existsAt(Calls++);
    }

    private sealed class FakeStore(bool removeOk = true, Func<int, bool>? installedAt = null) : IStorePackages
    {
        public int Checks; public string? Removed;
        public IReadOnlyList<StorePackageInfo> List() => [];
        public bool IsInstalled(string fullName) => (installedAt ?? (_ => false))(Checks++);
        public bool IsFamilyInstalled(string familyName) => throw new InvalidOperationException("the runner verifies the full name");
        public Task<(bool Ok, string? Error)> RemoveAsync(string fullName, CancellationToken ct)
        {
            Removed = fullName;
            return Task.FromResult((removeOk, removeOk ? null : "boom"));
        }
    }

    private static UninstallSnapshot Snap(AppKind kind = AppKind.Classic) =>
        new(kind, "App", "app", null, null, InstallScope.Machine, null, "\"" + Exe + "\" /S",
            kind == AppKind.Classic ? Key : null, kind == AppKind.Store ? "Pkg_1_x64__abc" : null, null,
            [], [], [], [], [], DateTime.UtcNow);

    private static UninstallEntry Entry() =>
        new("App", null, null, null, null, null, "\"" + Exe + "\" /S", false, null, null, false,
            InstallScope.Machine, Key);

    private static (UninstallerRunner Runner, FakeLauncher L, FakeInventory Inv, FakeStore S, List<TimeSpan> Delays) Make(
        Func<IJobHandle> start, Func<int, bool> existsAt, FakeStore? store = null)
    {
        var l = new FakeLauncher(start);
        var inv = new FakeInventory(existsAt);
        var s = store ?? new FakeStore();
        var delays = new List<TimeSpan>();
        var r = new UninstallerRunner(l, inv, s, @"C:\Windows", p => p == Exe,
            (t, _) => { delays.Add(t); return Task.CompletedTask; });
        return (r, l, inv, s, delays);
    }

    [Fact]
    public async Task Run_KeyRemoved_IsRemoved()
    {
        var (r, l, inv, _, delays) = Make(() => new FakeJob(0), _ => false);
        var res = await r.RunAsync(Snap(), Entry(), CancellationToken.None);
        Assert.Equal(UninstallOutcome.Removed, res.Outcome);
        Assert.False(res.RebootPending);
        Assert.Equal(Exe, l.LastExe);
        Assert.Equal("/S", l.LastArgs);
        Assert.Equal(1, inv.Calls);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Run_KeyRemovedLate_IsRemoved()
    {
        var (r, _, inv, _, delays) = Make(() => new FakeJob(0), n => n < 3);
        var res = await r.RunAsync(Snap(), Entry(), CancellationToken.None);
        Assert.Equal(UninstallOutcome.Removed, res.Outcome);
        Assert.Equal(4, inv.Calls);
        Assert.Equal(3, delays.Count);
        Assert.All(delays, d => Assert.Equal(TimeSpan.FromSeconds(1), d));
    }

    [Fact]
    public async Task Run_KeyStillPresent_IsStillInstalled()
    {
        var (r, _, inv, _, delays) = Make(() => new FakeJob(0), _ => true);
        var res = await r.RunAsync(Snap(), Entry(), CancellationToken.None);
        Assert.Equal(UninstallOutcome.StillInstalled, res.Outcome);
        Assert.Equal(10, inv.Calls);
        Assert.Equal(10, delays.Count);
    }

    [Theory]
    [InlineData(3010)]
    [InlineData(1641)]
    public async Task Run_RebootExitCode_RebootPending(int code)
    {
        var (r, _, _, _, _) = Make(() => new FakeJob(code), _ => false);
        var res = await r.RunAsync(Snap(), Entry(), CancellationToken.None);
        Assert.Equal(UninstallOutcome.Removed, res.Outcome);
        Assert.True(res.RebootPending);
    }

    [Fact]
    public async Task Run_Elevation740_NeedsAdmin()
    {
        var (r, _, inv, _, _) = Make(() => throw new ElevationRequiredException(), _ => false);
        var res = await r.RunAsync(Snap(), Entry(), CancellationToken.None);
        Assert.Equal(UninstallOutcome.NeedsAdmin, res.Outcome);
        Assert.Equal(0, inv.Calls);
    }

    [Fact]
    public async Task Run_LaunchWin32Error_Failed()
    {
        var (r, _, inv, _, _) = Make(() => throw new System.ComponentModel.Win32Exception(5, "denied"), _ => false);
        var res = await r.RunAsync(Snap(), Entry(), CancellationToken.None);
        Assert.Equal(UninstallOutcome.Failed, res.Outcome);
        Assert.False(string.IsNullOrEmpty(res.Detail));
        Assert.Equal(0, inv.Calls);
    }

    [Fact]
    public async Task Run_ParserNull_UninstallerMissing()
    {
        var (r, l, _, _, _) = Make(() => new FakeJob(0), _ => false);
        Assert.Equal(UninstallOutcome.UninstallerMissing, (await r.RunAsync(Snap(), null, CancellationToken.None)).Outcome);
        var noFile = Entry() with { UninstallString = @"""C:\Gone\x.exe"" /S" };
        Assert.Equal(UninstallOutcome.UninstallerMissing, (await r.RunAsync(Snap(), noFile, CancellationToken.None)).Outcome);
        Assert.Equal(0, l.Starts);
    }

    [Fact]
    public async Task Run_StopWaiting_StoppedWaiting()
    {
        var (r, _, inv, _, _) = Make(() => new FakeJob(0), _ => false);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var res = await r.RunAsync(Snap(), Entry(), cts.Token);
        Assert.Equal(UninstallOutcome.StoppedWaiting, res.Outcome);
        Assert.Equal(0, inv.Calls);
    }

    [Fact]
    public async Task Run_StoreRemoveAndVerify_Removed()
    {
        var store = new FakeStore(true, n => n < 1);
        var (r, l, inv, _, delays) = Make(() => new FakeJob(0), _ => true, store);
        var res = await r.RunAsync(Snap(AppKind.Store), null, CancellationToken.None);
        Assert.Equal(UninstallOutcome.Removed, res.Outcome);
        Assert.Equal("Pkg_1_x64__abc", store.Removed);
        Assert.Equal(0, l.Starts);
        Assert.Equal(0, inv.Calls);
        Assert.Single(delays);
    }

    [Fact]
    public async Task Run_StoreRemoveFails_Failed()
    {
        var store = new FakeStore(false);
        var (r, _, _, _, _) = Make(() => new FakeJob(0), _ => true, store);
        var res = await r.RunAsync(Snap(AppKind.Store), null, CancellationToken.None);
        Assert.Equal(UninstallOutcome.Failed, res.Outcome);
        Assert.Equal("boom", res.Detail);
        Assert.Equal(0, store.Checks);
    }

    [Fact]
    public async Task Run_StoreStillInstalled_StillInstalled()
    {
        var store = new FakeStore(true, _ => true);
        var (r, _, _, _, delays) = Make(() => new FakeJob(0), _ => true, store);
        var res = await r.RunAsync(Snap(AppKind.Store), null, CancellationToken.None);
        Assert.Equal(UninstallOutcome.StillInstalled, res.Outcome);
        Assert.Equal(10, store.Checks);
        Assert.Equal(10, delays.Count);
    }

    [Fact]
    public async Task Run_ClassicWithoutKey_FailsBeforeLaunch()
    {
        var (r, l, _, _, _) = Make(() => new FakeJob(0), _ => false);
        var res = await r.RunAsync(Snap() with { Key = null }, Entry(), CancellationToken.None);
        Assert.Equal(UninstallOutcome.Failed, res.Outcome);
        Assert.Equal(0, l.Starts);
    }

    [Fact]
    public async Task Run_StoreWithoutPackage_FailsBeforeRemove()
    {
        var store = new FakeStore();
        var (r, _, _, _, _) = Make(() => new FakeJob(0), _ => false, store);
        var res = await r.RunAsync(Snap(AppKind.Store) with { PackageFullName = null }, null, CancellationToken.None);
        Assert.Equal(UninstallOutcome.Failed, res.Outcome);
        Assert.Null(store.Removed);
    }

    [Fact]
    public async Task Run_LaunchThrowsOther_Failed()
    {
        var (r, _, _, _, _) = Make(() => throw new InvalidOperationException("nope"), _ => false);
        var res = await r.RunAsync(Snap(), Entry(), CancellationToken.None);
        Assert.Equal(UninstallOutcome.Failed, res.Outcome);
        Assert.Equal("nope", res.Detail);
    }

    [Fact]
    public async Task Run_WaitThrowsWin32_Failed()
    {
        var (r, _, inv, _, _) = Make(() => new ThrowingJob(), _ => false);
        var res = await r.RunAsync(Snap(), Entry(), CancellationToken.None);
        Assert.Equal(UninstallOutcome.Failed, res.Outcome);
        Assert.Equal(0, inv.Calls);
    }

    [Fact]
    public async Task Run_StopWaitingDuringVerify_KeepsRebootPending()
    {
        using var cts = new CancellationTokenSource();
        var l = new FakeLauncher(() => new FakeJob(3010));
        var r = new UninstallerRunner(l, new FakeInventory(_ => true), new FakeStore(), @"C:\Windows", p => p == Exe,
            (_, ct) => { cts.Cancel(); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; });
        var res = await r.RunAsync(Snap(), Entry(), cts.Token);
        Assert.Equal(UninstallOutcome.StoppedWaiting, res.Outcome);
        Assert.True(res.RebootPending);
    }

    private sealed class ThrowingJob : IJobHandle
    {
        public Task<int?> WaitForEmptyAsync(CancellationToken ct) => throw new System.ComponentModel.Win32Exception(5, "denied");
        public void Dispose() { }
    }
}
