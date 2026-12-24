using System.Text.Json;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Bridge;

public class BridgeRouterSuggestionsTests : IDisposable
{
    private readonly SuggestionRig _rig = new();
    private readonly List<string> _events = new();
    public void Dispose() => _rig.Dispose();

    private BridgeRouter Router(Task? scanGate = null, Func<SuggestionEngine>? factory = null)
    {
        var engine = factory is null ? _rig.Engine() : null;
        var scan = _rig.Scan();
        var store = new SettingsStore(Path.Combine(_rig.Tree.Root, "router-settings.json"));
        var personal = new PersonalDataClassifier(_rig.Env);
        var router = new BridgeRouter(new DiskMapService(), new DiskActions(_rig.Protection, personal, _rig.Bin), _rig.Protection,
            personal, new FakeAppHost(), () => new TreeScanner(scan, scanGate), settings: store, suggestions: factory ?? (() => engine!));
        router.EventEmitted += e => { lock (_events) _events.Add(e); };
        return router;
    }

    private static string Req(string method, object? p, string id = "1") =>
        JsonSerializer.Serialize(new { id, method, @params = p });

    private static string Raw(string method, string paramsJson) =>
        $$"""{"id":"1","method":"{{method}}","params":{{paramsJson}}}""";

    private static string ErrCode(string json) => JsonDocument.Parse(json).RootElement.GetProperty("error").GetProperty("code").GetString()!;
    private static JsonElement Result(string json) => JsonDocument.Parse(json).RootElement.GetProperty("result").Clone();

    private List<string> EventNames()
    {
        lock (_events) return _events.Select(e => JsonDocument.Parse(e).RootElement.GetProperty("event").GetString()!).ToList();
    }

    private async Task<JsonElement> WaitEvent(string name)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            lock (_events)
            {
                var hit = _events.FirstOrDefault(e => e.Contains($"\"event\":\"{name}\""));
                if (hit is not null) return JsonDocument.Parse(hit).RootElement.GetProperty("data").Clone();
            }
            await Task.Delay(10);
        }
        throw new TimeoutException(name);
    }

    private async Task<BridgeRouter> Scanned()
    {
        var r = Router();
        await r.HandleAsync(Req("scan.start", null));
        await WaitEvent("scan.done");
        return r;
    }

    private static async Task<string[]> Ids(BridgeRouter r) =>
        Result(await r.HandleAsync(Req("suggestions.get", null))).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("id").GetString()!).ToArray();

    [Fact]
    public async Task Bridge_SuggestionsGet_Shape()
    {
        _rig.Leftover(_rig.Roaming, "Postman");
        _rig.T.File(Path.Combine(_rig.Data, "old.iso"), 150 * SuggestionRig.MB, new DateTime(2024, 5, 17, 10, 0, 0, DateTimeKind.Utc));
        var gate = new TaskCompletionSource();
        var r = Router(gate.Task);

        Assert.Equal("no_scan", ErrCode(await r.HandleAsync(Req("suggestions.get", null))));
        await r.HandleAsync(Req("scan.start", null));
        var computing = Result(await r.HandleAsync(Req("suggestions.get", null)));
        Assert.True(computing.GetProperty("computing").GetBoolean());
        Assert.False(computing.TryGetProperty("items", out _));
        gate.SetResult();
        await WaitEvent("scan.done");

        var res = Result(await r.HandleAsync(Req("suggestions.get", null)));
        Assert.False(res.GetProperty("computing").GetBoolean());
        Assert.Equal(1, res.GetProperty("generation").GetInt32());
        Assert.Equal(7_000, res.GetProperty("recycleBin").GetProperty("bytes").GetInt64());
        Assert.Equal(3, res.GetProperty("recycleBin").GetProperty("count").GetInt64());
        Assert.Equal(long.MaxValue - 7_000, res.GetProperty("recycleBudgetBytes").GetInt64()); // R19: capacity − contents
        var items = res.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        var leftover = items.Single(i => i.GetProperty("name").GetString() == "Postman");
        Assert.Equal("g1-1", leftover.GetProperty("id").GetString());
        Assert.Equal("Leftovers", leftover.GetProperty("category").GetString());
        Assert.Equal(Path.Combine(_rig.Roaming, "Postman"), leftover.GetProperty("fullPath").GetString());
        Assert.Equal(50 * SuggestionRig.MB, leftover.GetProperty("sizeBytes").GetInt64());
        Assert.Equal("NotInstalled", leftover.GetProperty("reason").GetString());
        Assert.Equal("Certain", leftover.GetProperty("confidence").GetString());
        Assert.True(leftover.GetProperty("defaultSelected").GetBoolean());
        Assert.False(leftover.GetProperty("isPersonal").GetBoolean());
        Assert.False(leftover.GetProperty("tooLargeForRecycleBin").GetBoolean());
        Assert.False(leftover.GetProperty("requiresAdmin").GetBoolean());
        Assert.False(leftover.GetProperty("sizeUnknown").GetBoolean());
        Assert.EndsWith("Z", leftover.GetProperty("lastUsedUtc").GetString());
        var stale = items.Single(i => i.GetProperty("name").GetString() == "old.iso");
        Assert.Equal("StaleFiles", stale.GetProperty("category").GetString());
        Assert.Equal("2024-05-17T10:00:00.0000000Z", stale.GetProperty("lastUsedUtc").GetString());
        Assert.False(stale.GetProperty("defaultSelected").GetBoolean());
    }

    [Fact]
    public async Task Bridge_SuggestionsGet_WindowsTempWithoutElevation_SizeUnknown()
    {
        _rig.Protection = _rig.SandboxProtection();
        _rig.WinTempFile("old.log", 4_000);
        var r = Router();
        await r.HandleAsync(Req("scan.start", null));
        await WaitEvent("scan.done");

        var res = Result(await r.HandleAsync(Req("suggestions.get", null)));
        var win = res.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("reason").GetString() == "WindowsTemp");
        Assert.True(win.GetProperty("sizeUnknown").GetBoolean());
        Assert.True(win.GetProperty("requiresAdmin").GetBoolean());
        Assert.False(win.GetProperty("defaultSelected").GetBoolean());
        Assert.Equal(0, win.GetProperty("sizeBytes").GetInt64());
    }

    [Fact]
    public async Task Bridge_SuggestionsGet_AfterClean_IsNoScan()
    {
        _rig.Leftover(_rig.Roaming, "Postman");
        var r = await Scanned();
        var ids = await Ids(r);

        Assert.True(Result(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))).GetProperty("started").GetBoolean());
        var done = await WaitEvent("clean.done");

        Assert.Equal(50 * SuggestionRig.MB, done.GetProperty("freedBytes").GetInt64());
        Assert.Equal(1, done.GetProperty("cleaned").GetInt32());
        Assert.Equal(0, done.GetProperty("skipped").GetArrayLength());
        Assert.Equal("no_scan", ErrCode(await r.HandleAsync(Req("suggestions.get", null))));
        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))));
        var progress = await WaitEvent("clean.progress");
        Assert.Equal(0, progress.GetProperty("done").GetInt32());
        Assert.Equal(1, progress.GetProperty("total").GetInt32());
        Assert.Equal("Postman", progress.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Bridge_CleanDone_ReportsSkipsByDisplayName()
    {
        var dir = _rig.Leftover(_rig.Roaming, "Postman");
        var r = await Scanned();
        var ids = await Ids(r);
        File.WriteAllText(Path.Combine(dir, "fresh.txt"), "x");

        await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }));
        var done = await WaitEvent("clean.done");

        var skip = Assert.Single(done.GetProperty("skipped").EnumerateArray().ToList());
        Assert.Equal("Postman", skip.GetProperty("name").GetString());
        Assert.Equal("changed", skip.GetProperty("reason").GetString());
        Assert.Equal(0, done.GetProperty("cleaned").GetInt32());
    }

    [Fact]
    public async Task Bridge_CleanWhileCleaning_IsCleanBusy_AndSoIsScanStart()
    {
        _rig.Leftover(_rig.Roaming, "Postman");
        _rig.Bin.Gate = new ManualResetEventSlim(false);
        var r = await Scanned();
        var ids = await Ids(r);
        Assert.False(r.IsDeleting);

        Assert.True(Result(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))).GetProperty("started").GetBoolean());
        Assert.True(_rig.Bin.Entered.Wait(TimeSpan.FromSeconds(10))); // the clean is inside the bin call now

        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))));
        // Not scan_busy: the page reads that as "a scan is running" and would wait for a scan.done that never comes.
        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("scan.start", null))));
        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("suggestions.emptyRecycleBin", null))));
        Assert.True(r.IsDeleting);

        _rig.Bin.Gate.Set();
        await WaitEvent("clean.done");
        Assert.False(r.IsDeleting);
        lock (_events) _events.Clear();
        Assert.True(Result(await r.HandleAsync(Req("scan.start", null))).GetProperty("started").GetBoolean());
        Assert.Equal(2, (await WaitEvent("suggestions.ready")).GetProperty("generation").GetInt32());
        await WaitEvent("scan.done");
    }

    [Fact]
    public async Task Bridge_CleanWhileScanning_IsScanBusy()
    {
        _rig.Leftover(_rig.Roaming, "Postman");
        var gate = new TaskCompletionSource();
        var r = Router(gate.Task);
        await r.HandleAsync(Req("scan.start", null)); // held at the gate

        Assert.Equal("scan_busy", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids = new[] { "g1-1" }, personalConfirmed = false }))));

        gate.SetResult();
        await WaitEvent("scan.done");
        Assert.False(_rig.Bin.Entered.IsSet);
    }

    [Fact]
    public async Task Bridge_Clean_RejectsNonStringIds_AndMissingPersonalConfirmed()
    {
        _rig.Leftover(_rig.Roaming, "Postman");
        var r = await Scanned();
        var id = (await Ids(r))[0];

        foreach (var p in new[]
                 {
                     "{}",
                     """{"personalConfirmed":false}""",
                     """{"ids":"g1-1","personalConfirmed":false}""",
                     """{"ids":[1],"personalConfirmed":false}""",
                     """{"ids":[null],"personalConfirmed":false}""",
                     """{"ids":[["g1-1"]],"personalConfirmed":false}""",
                     $$"""{"ids":["{{id}}"]}""",
                     $$"""{"ids":["{{id}}"],"personalConfirmed":"true"}""",
                     $$"""{"ids":["{{id}}"],"personalConfirmed":1}""",
                     $$"""{"ids":["{{id}}"],"personalConfirmed":null}""",
                 })
            Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Raw("suggestions.clean", p))));

        var tooMany = Enumerable.Repeat(id, 10_001).ToArray();
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids = tooMany, personalConfirmed = false }))));
        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids = new[] { "g9-1" }, personalConfirmed = false }))));
        Assert.Equal("stale", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids = new[] { id, "nope" }, personalConfirmed = false }))));
        Assert.False(_rig.Bin.Entered.IsSet);
        Assert.DoesNotContain("clean.done", EventNames());

        // exactly 10 000 (duplicates of one valid id) is accepted
        var max = Enumerable.Repeat(id, 10_000).ToArray();
        Assert.True(Result(await r.HandleAsync(Req("suggestions.clean", new { ids = max, personalConfirmed = false }))).GetProperty("started").GetBoolean());
        var done = await WaitEvent("clean.done");
        Assert.Equal(1, done.GetProperty("cleaned").GetInt32());
        Assert.Single(_rig.Bin.Sent);
    }

    [Fact]
    public async Task Bridge_SuggestionsReady_PrecedesScanDone()
    {
        _rig.Leftover(_rig.Roaming, "Postman");
        var r = await Scanned();

        var names = EventNames();
        Assert.Equal(["suggestions.ready", "scan.done"], names);
        Assert.Equal(1, (await WaitEvent("suggestions.ready")).GetProperty("generation").GetInt32());
        // suggestions are already there when scan.done arrives
        Assert.Single(await Ids(r));
    }

    [Fact]
    public async Task Bridge_WhileEmptyingBin_CleanAndScanAreCleanBusy()
    {
        _rig.Leftover(_rig.Roaming, "Postman");
        var r = await Scanned();
        var ids = await Ids(r);
        _rig.BinInfo.EmptyGate = new ManualResetEventSlim(false);

        var emptying = r.HandleAsync(Req("suggestions.emptyRecycleBin", null));
        Assert.True(_rig.BinInfo.EmptyEntered.Wait(TimeSpan.FromSeconds(10)));

        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))));
        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("suggestions.emptyRecycleBin", null))));
        Assert.Equal("clean_busy", ErrCode(await r.HandleAsync(Req("scan.start", null))));
        Assert.True(r.IsDeleting);
        Assert.False(_rig.Bin.Entered.IsSet);

        _rig.BinInfo.EmptyGate.Set();
        Assert.True(Result(await emptying).GetProperty("emptied").GetBoolean());
        Assert.Equal(1, _rig.BinInfo.EmptyCalls);
        // the flag is cleared: the clean is accepted now
        Assert.True(Result(await r.HandleAsync(Req("suggestions.clean", new { ids, personalConfirmed = false }))).GetProperty("started").GetBoolean());
        await WaitEvent("clean.done");
    }

    [Fact]
    public async Task Bridge_Clean_EmptyIds_IsBadRequest_AndKeepsSuggestions()
    {
        _rig.Leftover(_rig.Roaming, "Postman");
        var r = await Scanned();

        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Req("suggestions.clean", new { ids = Array.Empty<string>(), personalConfirmed = false }))));

        Assert.Single(await Ids(r));
    }

    [Fact]
    public async Task Bridge_EngineFactoryFailure_IsNotCached_AndGetDoesNotCreateEngine()
    {
        _rig.Leftover(_rig.Roaming, "Postman");
        var calls = 0;
        var r = Router(factory: () =>
        {
            if (Interlocked.Increment(ref calls) == 1) throw new InvalidOperationException("first creation fails");
            return _rig.Engine();
        });

        Assert.Equal("no_scan", ErrCode(await r.HandleAsync(Req("suggestions.get", null))));
        Assert.Equal(0, calls); // answering no_scan did not create the engine

        await r.HandleAsync(Req("scan.start", null));
        await WaitEvent("scan.done");
        Assert.DoesNotContain("suggestions.ready", EventNames()); // build failed, scan.done still sent
        Assert.Equal("no_scan", ErrCode(await r.HandleAsync(Req("suggestions.get", null))));

        lock (_events) _events.Clear();
        await r.HandleAsync(Req("scan.start", null));
        await WaitEvent("scan.done");
        Assert.Equal(["suggestions.ready", "scan.done"], EventNames());
        Assert.Single(await Ids(r));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Bridge_EmptyRecycleBin_ReturnsEmptied()
    {
        var r = await Scanned();

        Assert.True(Result(await r.HandleAsync(Req("suggestions.emptyRecycleBin", null))).GetProperty("emptied").GetBoolean());

        Assert.Equal(1, _rig.BinInfo.EmptyCalls);
        Assert.Equal(0, Result(await r.HandleAsync(Req("suggestions.get", null))).GetProperty("recycleBin").GetProperty("bytes").GetInt64());
    }

    [Fact]
    public async Task Bridge_SuggestionMethods_RejectNonObjectParams()
    {
        var r = await Scanned();
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Raw("suggestions.clean", "[]"))));
        Assert.Equal("bad_request", ErrCode(await r.HandleAsync(Raw("suggestions.clean", "null"))));
    }
}
