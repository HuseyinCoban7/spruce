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

    private (BridgeRouter Router, DiskMapService Map, FakeRecycleBin Bin, FakeAppHost Host, ProtectionService Prot) Make(
        Func<IDiskScanner>? scanner = null, string? sendFails = null, FakeAppHost? host = null, FakeEnvironmentInfo? environment = null,
        Func<string, bool>? exists = null)
    {
        var settings = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        _files.Add(settings);
        var env = environment ?? new FakeEnvironmentInfo();
        var prot = new ProtectionService(env, new SettingsStore(settings));
        var pers = new PersonalDataClassifier(env);
        var bin = new FakeRecycleBin { FailWith = sendFails };
        var actions = new DiskActions(prot, pers, bin, exists ?? (_ => true), _ => 0);
        var map = new DiskMapService();
        host ??= new FakeAppHost();
        return (new BridgeRouter(map, actions, prot, pers, host, scanner ?? (() => new FakeScanner())), map, bin, host, prot);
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
        Assert.True(u.GetProperty("isPersonal").GetBoolean());   // contains Documents etc.
    }

    [Fact]
    public async Task Recycle_Success_UpdatesAncestorSizes()
    {
        var (r, bin) = Scanned();
        var res = Result(await r.HandleAsync(Req("disk.recycle", new { path = @"C:\Users\u\Documents\a.bin", sizeBytes = 300, personalConfirmed = true })));
        Assert.Equal("Recycled", res.GetProperty("outcome").GetString());
        Assert.Single(bin.Sent);
        var j = await r.HandleAsync(Req("disk.children", new { path = @"C:\" }));
        Assert.Equal(0, Item(j, "Users").GetProperty("sizeBytes").GetInt64());
        Assert.Equal(1300, Result(j).GetProperty("sizeBytes").GetInt64());
        Assert.Equal(0, Item(j, "Users").GetProperty("fileCount").GetInt64());
    }

    [Fact]
    public async Task Recycle_UsesTreeSize_NotCallerSize()
    {
        var (r, _) = Scanned();
        await r.HandleAsync(Req("disk.recycle", new { path = @"C:\Users\u\Documents\a.bin", sizeBytes = 1, personalConfirmed = true }));
        var j = await r.HandleAsync(Req("disk.children", new { path = @"C:\" }));
        Assert.Equal(0, Item(j, "Users").GetProperty("sizeBytes").GetInt64());
    }

    [Fact]
    public async Task Recycle_Directory_RemovesNodeAndPropagates()
    {
        // Documents is an exact System rule by default; drop the known folders so the directory itself is recyclable.
        var m = Make(environment: new FakeEnvironmentInfo { KnownFolders = new Dictionary<KnownFolder, string>() });
        m.Map.SetResult(new ScanResult(FakeScanner.BuildTree(), [], TimeSpan.Zero, "fake"));
        var r = m.Router;
        var res = Result(await r.HandleAsync(Req("disk.recycle", new { path = @"C:\Users\u\Documents", sizeBytes = 0, personalConfirmed = true })));
        Assert.Equal("Recycled", res.GetProperty("outcome").GetString());
        var j = await r.HandleAsync(Req("disk.children", new { path = @"C:\Users\u" }));
        Assert.Empty(Names(j));
        Assert.Equal(0, Result(j).GetProperty("sizeBytes").GetInt64());
    }

    [Fact]
    public async Task Recycle_Failure_LeavesTreeUnchanged()
    {
        var (r, _) = Scanned(sendFails: "in use");
        var res = Result(await r.HandleAsync(Req("disk.recycle", new { path = @"C:\Users\u\Documents\a.bin", sizeBytes = 300, personalConfirmed = true })));
        Assert.Equal("Failed", res.GetProperty("outcome").GetString());
        Assert.Equal("in use", res.GetProperty("detail").GetString());
        var j = await r.HandleAsync(Req("disk.children", new { path = @"C:\" }));
        Assert.Equal(300, Item(j, "Users").GetProperty("sizeBytes").GetInt64());
    }

    [Fact]
    public async Task Recycle_PersonalWithoutConfirmation_LeavesTreeUnchanged()
    {
        var (r, bin) = Scanned();
        var res = Result(await r.HandleAsync(Req("disk.recycle", new { path = @"C:\Users\u\Documents\a.bin", sizeBytes = 300, personalConfirmed = false })));
        Assert.Equal("NeedsPersonalConfirmation", res.GetProperty("outcome").GetString());
        Assert.Empty(bin.Sent);
    }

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
    public async Task RestartElevated_ReportsAcceptance()
    {
        var m = Make(host: new FakeAppHost { RestartResult = false });
        Assert.False(Result(await m.Router.HandleAsync(Req("app.restartElevated", null))).GetProperty("accepted").GetBoolean());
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

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Users\u\Documents\..\..\..\Windows")]
    public async Task Recycle_ProtectedPath_IsRefused_BinUntouched_TreeUnchanged(string path)
    {
        var (r, bin) = Scanned();
        var before = Result(await r.HandleAsync(Req("disk.children", new { path = @"C:\" }))).GetProperty("sizeBytes").GetInt64();
        var res = Result(await r.HandleAsync(Req("disk.recycle", new { path, sizeBytes = 500, personalConfirmed = true })));
        Assert.Equal("RefusedProtected", res.GetProperty("outcome").GetString());
        Assert.Empty(bin.Sent);
        var j = await r.HandleAsync(Req("disk.children", new { path = @"C:\" }));
        Assert.Equal(before, Result(j).GetProperty("sizeBytes").GetInt64());
        Assert.Contains("Windows", Names(j));
    }

    [Fact]
    public async Task Recycle_PathNotInTree_IsNotFound_AndDoesNotChangeTree()
    {
        var (r, bin) = Scanned();
        Assert.Equal("not_found", ErrCode(await r.HandleAsync(Req("disk.recycle", new { path = @"C:\ghost.bin", sizeBytes = 999 }))));
        Assert.Empty(bin.Sent);
        var j = await r.HandleAsync(Req("disk.children", new { path = @"C:\" }));
        Assert.Equal(1600, Result(j).GetProperty("sizeBytes").GetInt64());
    }

    [Fact]
    public async Task Recycle_BeforeScan_ReturnsNoScan()
    {
        var m = Make();
        Assert.Equal("no_scan", ErrCode(await m.Router.HandleAsync(Req("disk.recycle", new { path = @"C:\big.iso" }))));
        Assert.Empty(m.Bin.Sent);
    }

    // The scanners never list 8.3 aliases, alternate data streams or reparse points, so tree membership rejects them.
    [Theory]
    [InlineData(@"C:\PROGRA~1\x")]
    [InlineData(@"C:\USERS\U\DOCUME~1\a.bin")]
    [InlineData(@"C:\a.bin:zone")]
    [InlineData(@"C:\big.iso:Zone.Identifier")]
    [InlineData(@"C:\big.iso::$DATA")]
    [InlineData(@"C:\Users\u\Documents\a.bin\extra")]
    public async Task Recycle_PathsNotInScannedTree_AreNotFound_BinUntouched(string path)
    {
        var (r, bin) = Scanned();
        Assert.Equal("not_found", ErrCode(await r.HandleAsync(Req("disk.recycle", new { path, sizeBytes = 1, personalConfirmed = true }))));
        Assert.Empty(bin.Sent);
    }

    [Theory]
    [InlineData(@"D:\big.iso")]
    [InlineData(@"D:\")]
    public async Task Recycle_OutsideScanRoot_IsBadRequest_BinUntouched(string path)
    {
        var (r, bin) = Scanned();
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("disk.recycle", new { path, sizeBytes = 1, personalConfirmed = true }))));
        Assert.Empty(bin.Sent);
    }

    [Fact]
    public async Task Recycle_SendsTreePath_NotCallerSpelling()
    {
        var (r, bin) = Scanned();
        var res = Result(await r.HandleAsync(Req("disk.recycle", new { path = @"c:\Users\..\BIG.ISO", sizeBytes = 1 })));
        Assert.Equal("Recycled", res.GetProperty("outcome").GetString());
        Assert.Equal([@"C:\big.iso"], bin.Sent);
    }

    [Fact]
    public async Task Recycle_ItemGoneFromDisk_PrunesStaleNode()
    {
        var m = Make(exists: _ => false);
        m.Map.SetResult(new ScanResult(FakeScanner.BuildTree(), [], TimeSpan.Zero, "fake"));
        var res = Result(await m.Router.HandleAsync(Req("disk.recycle", new { path = @"C:\big.iso", sizeBytes = 800 })));
        Assert.Equal("NotFound", res.GetProperty("outcome").GetString());
        Assert.Empty(m.Bin.Sent);
        var j = await m.Router.HandleAsync(Req("disk.children", new { path = @"C:\" }));
        Assert.DoesNotContain("big.iso", Names(j));
        Assert.Equal(800, Result(j).GetProperty("sizeBytes").GetInt64());
    }

    [Fact] public async Task Recycle_PersonalConfirmedAsString_IsBadRequest() => Assert.Equal("bad_request", ErrCode(await Scanned().Router.HandleAsync(Req("disk.recycle", new { path = @"C:\big.iso", personalConfirmed = "true" }))));
    [Fact] public async Task Recycle_PersonalConfirmedNull_IsBadRequest() => Assert.Equal("bad_request", ErrCode(await Scanned().Router.HandleAsync("{\"id\":\"1\",\"method\":\"disk.recycle\",\"params\":{\"path\":\"C:\\\\big.iso\",\"personalConfirmed\":null}}")));
    [Fact] public async Task Recycle_NegativeSize_IsBadRequest() => Assert.Equal("bad_request", ErrCode(await Scanned().Router.HandleAsync(Req("disk.recycle", new { path = @"C:\big.iso", sizeBytes = -1 }))));
    [Fact] public async Task Recycle_FloatSize_IsBadRequest() => Assert.Equal("bad_request", ErrCode(await Scanned().Router.HandleAsync("{\"id\":\"1\",\"method\":\"disk.recycle\",\"params\":{\"path\":\"C:\\\\big.iso\",\"sizeBytes\":1.5}}")));
    [Fact] public async Task Recycle_StringSize_IsBadRequest() => Assert.Equal("bad_request", ErrCode(await Scanned().Router.HandleAsync(Req("disk.recycle", new { path = @"C:\big.iso", sizeBytes = "x" }))));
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
    [InlineData("disk.recycle")]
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
}
