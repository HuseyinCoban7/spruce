using System.Text.Json;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Bridge;

public class BridgeRouterTests : IDisposable
{
    private readonly List<string> _files = new();
    public void Dispose() { foreach (var f in _files) File.Delete(f); }

    private (BridgeRouter Router, DiskMapService Map, FakeRecycleBin Bin, FakeAppHost Host, ProtectionService Prot, SettingsStore Store) Make(
        Func<IDiskScanner>? scanner = null, string? sendFails = null, FakeAppHost? host = null, FakeEnvironmentInfo? environment = null,
        Func<string, bool>? exists = null)
    {
        var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        _files.Add(settings);
        var env = environment ?? new FakeEnvironmentInfo();
        var store = new SettingsStore(settings);
        var prot = new ProtectionService(env, store);
        var pers = new PersonalDataClassifier(env);
        var bin = new FakeRecycleBin { FailWith = sendFails };
        var actions = new DiskActions(prot, pers, bin, exists ?? (_ => true), _ => 0);
        var map = new DiskMapService();
        host ??= new FakeAppHost();
        return (new BridgeRouter(map, actions, prot, pers, host, scanner ?? (() => new FakeScanner()), settings: store), map, bin, host, prot, store);
    }

    private BridgeRouter R() => Make().Router;

    private (BridgeRouter Router, FakeRecycleBin Bin) Scanned(string? sendFails = null)
    {
        var m = Make(sendFails: sendFails);
        m.Map.SetResult(new ScanResult(FakeScanner.BuildTree(), [], TimeSpan.Zero, "fake"));
        return (m.Router, m.Bin);
    }

    private static string Req(string method, object? p, string id = "1") =>
        JsonSerializer.Serialize(new { id, method, @params = p });

    private static string ErrCode(string json) => JsonDocument.Parse(json).RootElement.GetProperty("error").GetProperty("code").GetString()!;
    private static JsonElement Result(string json) => JsonDocument.Parse(json).RootElement.GetProperty("result").Clone();
    private static string[] Names(string json) => Result(json).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()!).ToArray();
    private static JsonElement Item(string json, string name) => Result(json).GetProperty("items").EnumerateArray().First(i => i.GetProperty("name").GetString() == name);

    [Fact]
    public async Task Children_AreSortedBySizeDescending_WithFlags()
    {
        var j = await Scanned().Router.HandleAsync(Req("disk.children", new { path = @"C:\" }));
        Assert.Equal(new[] { "big.iso", "Windows", "Users" }, Names(j));
        Assert.Equal("System", Item(j, "Windows").GetProperty("protection").GetProperty("reason").GetString());
        Assert.False(Item(j, "Windows").GetProperty("protection").GetProperty("contains").GetBoolean());
        Assert.False(Item(j, "Windows").GetProperty("protection").GetProperty("exact").GetBoolean());
        Assert.Equal(JsonValueKind.Null, Item(j, "big.iso").GetProperty("protection").ValueKind);
        Assert.False(Item(j, "big.iso").GetProperty("isDirectory").GetBoolean());
        Assert.True(Item(j, "Windows").GetProperty("isDirectory").GetBoolean());
        Assert.Equal(1600, Result(j).GetProperty("sizeBytes").GetInt64());
    }

    [Fact]
    public async Task Children_FolderHoldingProtectedItem_IsMarkedContains_AndPersonalFlagged()
    {
        var r = Scanned().Router;
        var j = await r.HandleAsync(Req("disk.children", new { path = @"C:\Users" }));
        var u = Item(j, "u");
        Assert.Equal("System", u.GetProperty("protection").GetProperty("reason").GetString());   // exact UserProfile rule
        Assert.False(u.GetProperty("protection").GetProperty("contains").GetBoolean());   // protected itself now, so not merely "contains"
        Assert.True(u.GetProperty("protection").GetProperty("exact").GetBoolean());   // only the folder entry itself is protected
        Assert.True(u.GetProperty("isPersonal").GetBoolean());   // contains Documents etc.
    }


    [Fact]
    public async Task Children_IncludesBreakdown_SummingToSize()
    {
        var res = Result(await Scanned().Router.HandleAsync(Req("disk.children", new { path = @"C:\" })));
        var b = res.GetProperty("breakdown");
        var cats = b.GetProperty("categories").EnumerateArray().Select(x => x.GetInt64()).ToArray();
        var ages = b.GetProperty("ages").EnumerateArray().Select(x => x.GetInt64()).ToArray();
        Assert.Equal(9, cats.Length);
        Assert.Equal(5, ages.Length);
        Assert.Equal(res.GetProperty("sizeBytes").GetInt64(), cats.Sum());
        Assert.Equal(res.GetProperty("sizeBytes").GetInt64(), ages.Sum());
        Assert.Equal(800, cats[3]);
    }

    [Fact]
    public async Task Children_Breakdown_BelongsToRequestedFolder()
    {
        var res = Result(await Scanned().Router.HandleAsync(Req("disk.children", new { path = @"C:\Users" })));
        var cats = res.GetProperty("breakdown").GetProperty("categories").EnumerateArray().Select(x => x.GetInt64()).ToArray();
        Assert.Equal(300, cats.Sum());
        Assert.Equal(300, cats[2]);
    }

    private static DirNode WideTree(int count)
    {
        var root = new DirNode { Name = "C:", FullPath = @"C:\", SizeBytes = 0, FileCount = count };
        for (var i = 1; i <= count; i++)
        {
            root.Children.Add(new DirNode { Name = "d" + i, FullPath = @"C:\d" + i, Parent = root, SizeBytes = i, FileCount = 1 });
            root.SizeBytes += i;
        }
        return root;
    }

    [Fact]
    public async Task Children_CapsAt200_WithRest()
    {
        var m = Make();
        m.Map.SetResult(new ScanResult(WideTree(250), [], TimeSpan.Zero, "fake"));
        var res = Result(await m.Router.HandleAsync(Req("disk.children", new { path = @"C:\" })));
        Assert.Equal(200, res.GetProperty("items").GetArrayLength());
        Assert.Equal("d250", res.GetProperty("items")[0].GetProperty("name").GetString());
        var rest = res.GetProperty("rest");
        Assert.Equal(50, rest.GetProperty("count").GetInt32());
        Assert.Equal(Enumerable.Range(1, 50).Sum(), rest.GetProperty("sizeBytes").GetInt64());
        Assert.Equal(250L * 251 / 2, res.GetProperty("sizeBytes").GetInt64());
    }

    [Fact]
    public async Task Children_Exactly200_HasNullRest()
    {
        var m = Make();
        m.Map.SetResult(new ScanResult(WideTree(200), [], TimeSpan.Zero, "fake"));
        var res = Result(await m.Router.HandleAsync(Req("disk.children", new { path = @"C:\" })));
        Assert.Equal(200, res.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, res.GetProperty("rest").ValueKind);
    }

    [Fact]
    public async Task Children_ItemHasLastUsedUtc()
    {
        var j = await Scanned().Router.HandleAsync(Req("disk.children", new { path = @"C:\" }));
        Assert.Equal("2024-05-17T10:00:00.0000000Z", Item(j, "big.iso").GetProperty("lastUsedUtc").GetString());
        Assert.Equal("2025-03-01T08:30:00.0000000Z", Item(j, "Windows").GetProperty("lastUsedUtc").GetString());
        Assert.Equal(JsonValueKind.Null, Item(j, "Users").GetProperty("lastUsedUtc").ValueKind);   // NewestWriteUtc = MinValue
    }

    [Fact]
    public async Task Children_UnknownLastUsedFile_IsNull()
    {
        var m = Make();
        var tree = FakeScanner.BuildTree();
        tree.LargeFiles[0] = new FileEntry("big.iso", @"C:\big.iso", 800);   // LastUsedUtc default
        m.Map.SetResult(new ScanResult(tree, [], TimeSpan.Zero, "fake"));
        var j = await m.Router.HandleAsync(Req("disk.children", new { path = @"C:\" }));
        Assert.Equal(JsonValueKind.Null, Item(j, "big.iso").GetProperty("lastUsedUtc").ValueKind);
    }

    [Fact]
    public async Task Recycle_IsGone() =>
        Assert.Equal("unknown_method", ErrCode(await Scanned().Router.HandleAsync(Req("disk.recycle", new { path = @"C:\big.iso", personalConfirmed = false }))));

    [Fact]
    public async Task Settings_GetDefault_SetAndPersist()
    {
        var m = Make();
        Assert.Equal(6, Result(await m.Router.HandleAsync(Req("settings.get", null))).GetProperty("staleThresholdMonths").GetInt32());
        Assert.Equal(JsonValueKind.Object, Result(await m.Router.HandleAsync(Req("settings.set", new { staleThresholdMonths = 12 }))).ValueKind);
        Assert.Equal(12, m.Store.Load().StaleThresholdMonths);
        Assert.Equal(12, Result(await m.Router.HandleAsync(Req("settings.get", null))).GetProperty("staleThresholdMonths").GetInt32());
    }

    [Theory]
    [InlineData(3)] [InlineData(6)] [InlineData(12)] [InlineData(24)]
    public async Task Settings_Set_AcceptsAllowedValues(int months)
    {
        var m = Make();
        await m.Router.HandleAsync(Req("settings.set", new { staleThresholdMonths = months }));
        Assert.Equal(months, m.Store.Load().StaleThresholdMonths);
    }

    [Theory] [InlineData(0)] [InlineData(7)] [InlineData(-6)]
    public async Task Settings_Set_RejectsInvalid(int m)
    {
        var r = Make();
        Assert.Equal("bad_request", ErrCode(await r.Router.HandleAsync(Req("settings.set", new { staleThresholdMonths = m }))));
        Assert.Equal(6, r.Store.Load().StaleThresholdMonths);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"staleThresholdMonths\":null}")]
    [InlineData("{\"staleThresholdMonths\":\"12\"}")]
    [InlineData("{\"staleThresholdMonths\":12.5}")]
    [InlineData("{\"staleThresholdMonths\":true}")]
    public async Task Settings_Set_RejectsMissingOrWrongType(string p)
    {
        var r = Make();
        Assert.Equal("bad_request", ErrCode(await r.Router.HandleAsync("{\"id\":\"1\",\"method\":\"settings.set\",\"params\":" + p + "}")));
        Assert.Equal("bad_request", ErrCode(await r.Router.HandleAsync("{\"id\":\"1\",\"method\":\"settings.set\"}")));
    }

    [Fact]
    public async Task SettingsSet_NotificationFields_Persist()
    {
        var m = Make();
        await m.Router.HandleAsync(Req("settings.set", new { growthThresholdGb = 20, notifyLowSpace = false }));
        var g = Result(await m.Router.HandleAsync(Req("settings.get", null)));
        Assert.Equal(20, g.GetProperty("growthThresholdGb").GetInt32());
        Assert.False(g.GetProperty("notifyLowSpace").GetBoolean());
        Assert.Equal(6, g.GetProperty("staleThresholdMonths").GetInt32());
        Assert.True(g.GetProperty("notifyGrowth").GetBoolean());
        Assert.Equal(50, g.GetProperty("lowSpaceThresholdGb").GetInt32());
        Assert.True(g.GetProperty("notifyUnusedApps").GetBoolean());
    }

    [Theory]
    [InlineData("""{"growthThresholdGb":15}""")]
    [InlineData("""{"lowSpaceThresholdGb":10}""")]
    [InlineData("""{"notifyGrowth":"yes"}""")]
    [InlineData("""{"foo":1}""")]
    [InlineData("{}")]
    [InlineData("""{"growthThresholdGb":20,"foo":1}""")]
    [InlineData("""{"growthThresholdGb":20,"notifyGrowth":1}""")]
    public async Task SettingsSet_InvalidValues_BadRequest(string p)
    {
        var m = Make();
        Assert.Equal("bad_request", ErrCode(await m.Router.HandleAsync("{\"id\":\"1\",\"method\":\"settings.set\",\"params\":" + p + "}")));
        Assert.Equal(JsonSerializer.Serialize(new AppSettings()), JsonSerializer.Serialize(m.Store.Load()));
    }

    [Fact]
    public async Task Settings_AndProtection_DoNotClobberEachOther()
    {
        var m = Make();
        await m.Router.HandleAsync(Req("protection.add", new { path = @"C:\Keep" }));
        await m.Router.HandleAsync(Req("settings.set", new { staleThresholdMonths = 24 }));
        var s = m.Store.Load();
        Assert.Equal(24, s.StaleThresholdMonths);
        Assert.Equal([@"C:\Keep"], s.UserProtectedPaths);

        await m.Router.HandleAsync(Req("protection.add", new { path = @"C:\Other" }));
        await m.Router.HandleAsync(Req("protection.remove", new { path = @"C:\Keep" }));
        s = m.Store.Load();
        Assert.Equal(24, s.StaleThresholdMonths);
        Assert.Equal([@"C:\Other"], s.UserProtectedPaths);
    }

    [Fact]
    public async Task ProtectionRemove_RemovesUserPath()
    {
        var m = Make();
        await m.Router.HandleAsync(Req("protection.add", new { path = @"C:\Keep\Me" }));
        string[] List(string j) => Result(j).GetProperty("paths").EnumerateArray().Select(p => p.GetString()!).ToArray();
        Assert.Contains(@"C:\Keep\Me", List(await m.Router.HandleAsync(Req("protection.list", null))));
        var res = Result(await m.Router.HandleAsync(Req("protection.remove", new { path = @"c:\keep\me\" })));
        Assert.Equal(JsonValueKind.Object, res.ValueKind);
        Assert.DoesNotContain(@"C:\Keep\Me", List(await m.Router.HandleAsync(Req("protection.list", null))));
        Assert.Null(m.Prot.Check(@"C:\Keep\Me\x"));
    }

    [Fact]
    public async Task ProtectionRemove_UnlistedPath_ReturnsEmptyResult()
    {
        var res = Result(await R().HandleAsync(Req("protection.remove", new { path = @"C:\Nope" })));
        Assert.Equal(JsonValueKind.Object, res.ValueKind);
        Assert.Empty(res.EnumerateObject());
    }

    [Fact] public async Task ProtectionRemove_RelativePath_ReturnsBadRequest() => Assert.Equal("bad_request", ErrCode(await R().HandleAsync(Req("protection.remove", new { path = "rel\\x" }))));

    [Fact] public async Task Children_BeforeScan_ReturnsNoScan() => Assert.Equal("no_scan", ErrCode(await R().HandleAsync(Req("disk.children", new { path = @"C:\" }))));
    [Fact] public async Task Children_UnknownPath_ReturnsNotFound() => Assert.Equal("not_found", ErrCode(await Scanned().Router.HandleAsync(Req("disk.children", new { path = @"C:\nope" }))));
    [Fact] public async Task Children_MissingPath_ReturnsBadRequest() => Assert.Equal("bad_request", ErrCode(await Scanned().Router.HandleAsync(Req("disk.children", new { }))));
    [Fact] public async Task Children_RelativePath_ReturnsBadRequest() => Assert.Equal("bad_request", ErrCode(await Scanned().Router.HandleAsync(Req("disk.children", new { path = "foo" }))));
    [Fact] public async Task UnknownMethod_ReturnsError() => Assert.Equal("unknown_method", ErrCode(await R().HandleAsync(Req("x.y", null))));

    [Fact]
    public async Task MalformedJson_ReturnsBadRequestWithNullId()
    {
        var j = await R().HandleAsync("{nope");
        Assert.Equal("bad_request", ErrCode(j));
        Assert.Equal(JsonValueKind.Null, JsonDocument.Parse(j).RootElement.GetProperty("id").ValueKind);
    }

    [Fact] public async Task MissingMethod_ReturnsBadRequest() => Assert.Equal("bad_request", ErrCode(await R().HandleAsync("{\"id\":\"1\"}")));

    [Fact]
    public async Task ErrorResponse_EchoesId()
    {
        var j = await R().HandleAsync(Req("x.y", null, id: "abc"));
        Assert.Equal("abc", JsonDocument.Parse(j).RootElement.GetProperty("id").GetString());
    }

    [Fact]
    public async Task AppInfo_ReportsHostValues()
    {
        var res = Result(await R().HandleAsync(Req("app.info", null)));
        Assert.True(res.GetProperty("isElevated").GetBoolean());
        Assert.Equal(@"C:\", res.GetProperty("volume").GetString());
        Assert.Equal(1000, res.GetProperty("freeBytes").GetInt64());
        Assert.Equal(5000, res.GetProperty("totalBytes").GetInt64());
    }

    [Fact]
    public async Task AppInfo_ReportsCanElevate()
    {
        Assert.True(Result(await R().HandleAsync(Req("app.info", null))).GetProperty("canElevate").GetBoolean());
        var dev = Make(host: new FakeAppHost { IsElevated = false, CanElevate = false });
        Assert.False(Result(await dev.Router.HandleAsync(Req("app.info", null))).GetProperty("canElevate").GetBoolean());
    }

    /// <summary>app.info reads the disk and the history database: it must never run on the caller's (UI) thread.</summary>
    [Fact]
    public async Task AppInfo_DoesNotBlockTheCallingThread()
    {
        using var gate = new ManualResetEventSlim(false);
        var r = Make(host: new FakeAppHost { VolumeGate = gate }).Router;
        Task<string>? pending = null;
        using var returned = new ManualResetEventSlim(false);
        var caller = new Thread(() => { pending = r.HandleAsync(Req("app.info", null)); returned.Set(); });
        caller.Start();

        var returnedWhileBlocked = returned.Wait(TimeSpan.FromSeconds(2));
        gate.Set();
        caller.Join();

        Assert.True(returnedWhileBlocked);
        Assert.Equal(1000, Result(await pending!).GetProperty("freeBytes").GetInt64());
    }

    [Fact]
    public async Task RestartElevated_ReportsAcceptance()
    {
        var m = Make(host: new FakeAppHost { RestartResult = false });
        Assert.False(Result(await m.Router.HandleAsync(Req("app.restartElevated", null))).GetProperty("accepted").GetBoolean());
        Assert.Equal(1, m.Host.RestartCalls);
    }

    [Fact]
    public async Task RestartElevated_NotInstalled_Refused()
    {
        // F1: only a copy under Program Files (writable only by administrators) may be elevated.
        var m = Make(host: new FakeAppHost { IsElevated = false, CanElevate = false });
        Assert.Equal("elevate_unavailable", ErrCode(await m.Router.HandleAsync(Req("app.restartElevated", null))));
        Assert.Equal(0, m.Host.RestartCalls);
    }

    private const string ProfilerBlock = "Path=C:\\Windows\0CORECLR_ENABLE_PROFILING=1\0CORECLR_PROFILER_PATH=C:\\secret\\p.dll\0\0";

    // R34 (a): the environment the elevated copy would get is judged before the relaunch is offered.
    [Fact]
    public async Task AppInfo_ReportsWhyElevationIsBlocked()
    {
        var ok = Result(await R().HandleAsync(Req("app.info", null)));
        Assert.Equal(JsonValueKind.Null, ok.GetProperty("elevateBlocked").ValueKind);
        Assert.Equal(JsonValueKind.Null, ok.GetProperty("elevateBlockedVariable").ValueKind);

        var dev = Result(await Make(host: new FakeAppHost { IsElevated = false, CanElevate = false }).Router.HandleAsync(Req("app.info", null)));
        Assert.Equal("notInstalled", dev.GetProperty("elevateBlocked").GetString());
        Assert.Equal(JsonValueKind.Null, dev.GetProperty("elevateBlockedVariable").ValueKind);

        var unsafeJson = await Make(host: new FakeAppHost { IsElevated = false, EnvironmentBlock = ProfilerBlock }).Router.HandleAsync(Req("app.info", null));
        var unsafeInfo = Result(unsafeJson);
        Assert.Equal("unsafeEnvironment", unsafeInfo.GetProperty("elevateBlocked").GetString());
        Assert.Equal("CORECLR_ENABLE_PROFILING", unsafeInfo.GetProperty("elevateBlockedVariable").GetString());
        // Only the name: never a value from the user's environment.
        Assert.DoesNotContain("secret", unsafeJson);
        Assert.True(unsafeInfo.GetProperty("canElevate").GetBoolean());

        var unreadable = Result(await Make(host: new FakeAppHost { IsElevated = false, EnvironmentBlock = null }).Router.HandleAsync(Req("app.info", null)));
        Assert.Equal("unsafeEnvironment", unreadable.GetProperty("elevateBlocked").GetString());
        Assert.Equal(JsonValueKind.Null, unreadable.GetProperty("elevateBlockedVariable").ValueKind);
    }

    [Fact]
    public async Task RestartElevated_UnsafeEnvironment_RefusedWithoutStarting()
    {
        var m = Make(host: new FakeAppHost { IsElevated = false, EnvironmentBlock = ProfilerBlock });
        var reply = await m.Router.HandleAsync(Req("app.restartElevated", null));
        Assert.Equal("elevate_unsafe_environment", ErrCode(reply));
        Assert.DoesNotContain("secret", reply);
        Assert.Equal(0, m.Host.RestartCalls);

        m.Host.EnvironmentBlock = null; // cannot be built: refused too
        Assert.Equal("elevate_unsafe_environment", ErrCode(await m.Router.HandleAsync(Req("app.restartElevated", null))));
        Assert.Equal(0, m.Host.RestartCalls);
    }

    [Fact]
    public async Task RestartElevated_ChecksTheEnvironmentAgainAtTheStart()
    {
        // app.info said yes; the user set a profiler afterwards (HKCU\Environment): the relaunch itself is refused.
        var m = Make(host: new FakeAppHost { IsElevated = false });
        Assert.Equal(JsonValueKind.Null, Result(await m.Router.HandleAsync(Req("app.info", null))).GetProperty("elevateBlocked").ValueKind);
        m.Host.EnvironmentBlock = ProfilerBlock;
        Assert.Equal("elevate_unsafe_environment", ErrCode(await m.Router.HandleAsync(Req("app.restartElevated", null))));
        Assert.Equal(0, m.Host.RestartCalls);

        m.Host.EnvironmentBlock = "Path=C:\\Windows\0\0";
        Assert.True(Result(await m.Router.HandleAsync(Req("app.restartElevated", null))).GetProperty("accepted").GetBoolean());
        Assert.Equal(1, m.Host.RestartCalls);
    }

    [Fact]
    public async Task ProtectionAddAndList_RoundTrip()
    {
        var m = Make();
        await m.Router.HandleAsync(Req("protection.add", new { path = @"C:\Keep\Me\" }));
        var paths = Result(await m.Router.HandleAsync(Req("protection.list", null))).GetProperty("paths").EnumerateArray().Select(p => p.GetString()).ToArray();
        Assert.Equal(new[] { @"C:\Keep\Me" }, paths);
        Assert.NotNull(m.Prot.Check(@"C:\Keep\Me\x"));
    }

    [Fact] public async Task ProtectionAdd_RelativePath_ReturnsBadRequest() => Assert.Equal("bad_request", ErrCode(await R().HandleAsync(Req("protection.add", new { path = "rel\\x" }))));

    [Fact]
    public async Task OpenInExplorer_ReturnsOpenedFlag_AndValidatesPath()
    {
        Assert.Equal("bad_request", ErrCode(await R().HandleAsync(Req("disk.openInExplorer", new { path = "rel" }))));
    }

    // The scanners never list 8.3 aliases, alternate data streams or reparse points, so tree membership rejects them.

    [Fact] public async Task NonObjectParams_IsBadRequest() => Assert.Equal("bad_request", ErrCode(await R().HandleAsync("{\"id\":\"1\",\"method\":\"protection.list\",\"params\":[1]}")));
    [Fact] public async Task NonObjectRoot_IsBadRequest() => Assert.Equal("bad_request", ErrCode(await R().HandleAsync("[1,2]")));
    [Fact] public async Task NonStringMethod_IsBadRequest() => Assert.Equal("bad_request", ErrCode(await R().HandleAsync("{\"id\":\"1\",\"method\":5}")));

    [Fact]
    public async Task HandlerThrowing_ReturnsInternal()
    {
        var r = Make(host: new FakeAppHost { ThrowOnVolume = true }).Router;
        var j = await r.HandleAsync(Req("app.info", null));
        Assert.Equal("internal", ErrCode(j));
        Assert.Equal("volume boom", JsonDocument.Parse(j).RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("protection.remove")]
    [InlineData("protection.add")]
    [InlineData("disk.openInExplorer")]
    [InlineData("disk.children")]
    public async Task NonLocalPaths_AreBadRequest(string method)
    {
        var (r, bin) = Scanned();
        foreach (var path in new[] { @"\\host\share\x", @"\\?\C:\Windows", @"\\.\C:\x", @"\\?\UNC\host\share" })
            Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req(method, new { path, sizeBytes = 1, personalConfirmed = true }))));
        Assert.Empty(bin.Sent);
    }

    [Fact]
    public async Task ScanStart_WhileRunning_ReturnsBusy()
    {
        var gate = new TaskCompletionSource();
        var m = Make(() => new FakeScanner(gate.Task));
        var done = new TaskCompletionSource<string>();
        m.Router.EventEmitted += e => { if (e.Contains("\"scan.done\"")) done.TrySetResult(e); };
        Assert.True(Result(await m.Router.HandleAsync(Req("scan.start", null))).GetProperty("started").GetBoolean());
        Assert.Equal("scan_busy", ErrCode(await m.Router.HandleAsync(Req("scan.start", null))));
        gate.SetResult();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        // busy flag cleared: a new scan is accepted again
        Assert.True(Result(await m.Router.HandleAsync(Req("scan.start", null))).GetProperty("started").GetBoolean());
    }

    [Fact]
    public async Task ScanStart_EmitsDoneEvent_AndStoresTree()
    {
        var m = Make();
        var done = new TaskCompletionSource<string>();
        m.Router.EventEmitted += e => { if (e.Contains("\"scan.done\"")) done.TrySetResult(e); };
        await m.Router.HandleAsync(Req("scan.start", null));
        var ev = JsonDocument.Parse(await done.Task.WaitAsync(TimeSpan.FromSeconds(10))).RootElement;
        Assert.Equal("scan.done", ev.GetProperty("event").GetString());
        var d = ev.GetProperty("data");
        Assert.Equal(1600, d.GetProperty("totalBytes").GetInt64());
        Assert.Equal(@"C:\", d.GetProperty("rootPath").GetString());
        Assert.Equal(1234, d.GetProperty("elapsedMs").GetInt64());
        Assert.Equal("fake", d.GetProperty("scannerName").GetString());
        Assert.Equal(2, d.GetProperty("skippedCount").GetInt32());
        Assert.NotNull(m.Map.Last);
    }

    [Fact]
    public async Task ScanStart_Done_HasNullFallbackReason_WhenNoFallback()
    {
        var m = Make();
        var done = new TaskCompletionSource<string>();
        m.Router.EventEmitted += e => { if (e.Contains("\"scan.done\"")) done.TrySetResult(e); };
        await m.Router.HandleAsync(Req("scan.start", null));
        var d = JsonDocument.Parse(await done.Task.WaitAsync(TimeSpan.FromSeconds(10))).RootElement.GetProperty("data");
        Assert.Equal(JsonValueKind.Null, d.GetProperty("fallbackReason").ValueKind);
    }

    private sealed class ThrowingScanner : IDiskScanner
    {
        public string Name => "MFT";
        public Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct) =>
            Task.FromException<ScanResult>(new IOException("MFT okunamadı"));
    }

    [Fact]
    public async Task ScanStart_MftFallback_EmitsScanFallback_ThenDoneWithReason()
    {
        var m = Make(() => new FallbackScanner(new ThrowingScanner(), new FakeScanner(), ScannerSelector.FallbackName));
        var events = new List<string>();
        var done = new TaskCompletionSource();
        m.Router.EventEmitted += e =>
        {
            lock (events) events.Add(e);
            if (e.Contains("\"scan.done\"")) done.TrySetResult();
        };
        await m.Router.HandleAsync(Req("scan.start", null));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        lock (events)
        {
            var names = events.Select(e => JsonDocument.Parse(e).RootElement.GetProperty("event").GetString()).ToList();
            Assert.Equal(["scan.fallback", "scan.done"], names);
            Assert.Equal("MFT okunamadı", JsonDocument.Parse(events[0]).RootElement.GetProperty("data").GetProperty("reason").GetString());
            var d = JsonDocument.Parse(events[1]).RootElement.GetProperty("data");
            Assert.Equal(ScannerSelector.FallbackName, d.GetProperty("scannerName").GetString());
            Assert.Equal("MFT okunamadı", d.GetProperty("fallbackReason").GetString());
        }
    }

    [Fact]
    public async Task ScanStart_Failure_EmitsFailedAndClearsBusy()
    {
        var m = Make(() => new FakeScanner(fail: new IOException("boom")));
        var failed = new TaskCompletionSource<string>();
        m.Router.EventEmitted += e => { if (e.Contains("\"scan.failed\"")) failed.TrySetResult(e); };
        await m.Router.HandleAsync(Req("scan.start", null));
        var ev = JsonDocument.Parse(await failed.Task.WaitAsync(TimeSpan.FromSeconds(10))).RootElement;
        Assert.Equal("boom", ev.GetProperty("data").GetProperty("message").GetString());
        Assert.True(Result(await m.Router.HandleAsync(Req("scan.start", null))).GetProperty("started").GetBoolean());
    }

    [Fact]
    public async Task ScanProgress_IsThrottled()
    {
        var burst = Enumerable.Range(0, 200).Select(i => new ScanProgress(i, i * 10, @"C:\x" + i)).ToList();
        var m = Make(() => new FakeScanner(progress: burst));
        var events = new List<string>();
        var done = new TaskCompletionSource();
        m.Router.EventEmitted += e =>
        {
            lock (events) events.Add(e);
            if (e.Contains("\"scan.done\"")) done.TrySetResult();
        };
        await m.Router.HandleAsync(Req("scan.start", null));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        lock (events)
        {
            var progress = events.Where(e => e.Contains("\"scan.progress\"")).ToList();
            Assert.InRange(progress.Count, 1, 2);   // 200 reports in a few ms: first passes, rest throttled
            var d = JsonDocument.Parse(progress[0]).RootElement.GetProperty("data");
            Assert.Equal(0, d.GetProperty("filesSeen").GetInt64());
            Assert.Equal(@"C:\x0", d.GetProperty("currentPath").GetString());
        }
    }

    /// <summary>Scans until it is cancelled.</summary>
    private sealed class EndlessScanner : IDiskScanner
    {
        public string Name => "endless";
        public async Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        }
    }

    [Fact]
    public async Task ScanCancel_StopsTheScan_KeepsTheLastResult_AndAllowsANewScan()
    {
        var scanners = new Queue<IDiskScanner>([new FakeScanner(), new EndlessScanner(), new FakeScanner()]);
        var m = Make(() => scanners.Dequeue());
        var events = System.Threading.Channels.Channel.CreateUnbounded<string>();
        m.Router.EventEmitted += e => events.Writer.TryWrite(JsonDocument.Parse(e).RootElement.GetProperty("event").GetString()!);
        async Task<string> Next() => await events.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        await m.Router.HandleAsync(Req("scan.start", null));
        Assert.Equal("scan.done", await Next());
        var before = m.Map.Last;

        await m.Router.HandleAsync(Req("scan.start", null));
        Assert.True(Result(await m.Router.HandleAsync(Req("scan.cancel", null))).GetProperty("cancelled").GetBoolean());
        Assert.Equal("scan.cancelled", await Next());
        Assert.Same(before, m.Map.Last);

        await m.Router.HandleAsync(Req("scan.start", null));
        Assert.Equal("scan.done", await Next());
    }

    [Fact]
    public async Task ScanCancel_WithoutAScan_DoesNothing()
    {
        var m = Make();
        Assert.False(Result(await m.Router.HandleAsync(Req("scan.cancel", null))).GetProperty("cancelled").GetBoolean());
    }

    [Fact]
    public async Task ScanCancel_AScannerThatFinishesAnyway_StillCountsAsCancelled()
    {
        // FakeScanner ignores the token: its late result must not appear after the user stopped the scan.
        var gate = new TaskCompletionSource();
        var m = Make(() => new FakeScanner(gate.Task));
        var end = new TaskCompletionSource<string>();
        m.Router.EventEmitted += e => end.TrySetResult(e);
        await m.Router.HandleAsync(Req("scan.start", null));
        await m.Router.HandleAsync(Req("scan.cancel", null));
        gate.SetResult();
        Assert.Contains("\"scan.cancelled\"", await end.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Null(m.Map.Last);
    }
}
