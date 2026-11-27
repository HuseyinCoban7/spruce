using System.Text.Json;
using Microsoft.Data.Sqlite;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.History;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Bridge;

public class BridgeRouterHistoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-" + Guid.NewGuid());

    public BridgeRouterHistoryTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private BridgeRouter Make(HistoryService? history, string? badPath = null)
    {
        var settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var env = new FakeEnvironmentInfo();
        var prot = new ProtectionService(env, settings);
        var pers = new PersonalDataClassifier(env);
        var actions = new DiskActions(prot, pers, new FakeRecycleBin(), _ => true, _ => 0);
        return new BridgeRouter(new DiskMapService(), actions, prot, pers, new FakeAppHost(), () => new FakeScanner(),
            settings: settings, history: history, historyBadPath: badPath);
    }

    private HistoryService Service(string? file = null) => new(new HistoryStore(Path.Combine(_dir, file ?? "history.db")), () => DateTime.UtcNow);

    private static string Req(string method, object? p) => JsonSerializer.Serialize(new { id = "1", method, @params = p });
    private static string ErrCode(string json) => JsonDocument.Parse(json).RootElement.GetProperty("error").GetProperty("code").GetString()!;
    private static JsonElement Result(string json) => JsonDocument.Parse(json).RootElement.GetProperty("result").Clone();

    private static async Task<List<string>> ScanAndCollect(BridgeRouter r)
    {
        var names = new List<string>();
        var finished = new TaskCompletionSource();
        r.EventEmitted += e =>
        {
            var name = JsonDocument.Parse(e).RootElement.GetProperty("event").GetString()!;
            lock (names) names.Add(name);
            if (name is "scan.done" or "scan.failed") finished.TrySetResult();
        };
        await r.HandleAsync(Req("scan.start", null));
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
        lock (names) return names.ToList();
    }

    [Fact]
    public async Task Scan_RecordsSnapshot_AndEmitsHistoryUpdatedBeforeScanDone()
    {
        var svc = Service();
        var names = await ScanAndCollect(Make(svc));

        Assert.Contains("history.updated", names);
        Assert.True(names.IndexOf("history.updated") < names.IndexOf("scan.done"));
        Assert.True(names.IndexOf("suggestions.ready") < 0 || names.IndexOf("suggestions.ready") < names.IndexOf("scan.done"));
        var h = Assert.Single(new HistoryStore(Path.Combine(_dir, "history.db")).Headers());
        Assert.Equal(SnapshotKind.Manual, h.Kind);
        Assert.Equal(4000, h.UsedBytes);   // FakeAppHost: free 1000 of total 5000
        Assert.Equal(5000, h.TotalBytes);
    }

    [Fact]
    public async Task Scan_HistoryFailure_StillScanDone()
    {
        // Parent "directory" is a file, so the store can never initialise.
        var blocker = Path.Combine(_dir, "blocker");
        File.WriteAllText(blocker, "x");
        var names = await ScanAndCollect(Make(Service(Path.Combine("blocker", "history.db"))));

        Assert.Contains("scan.done", names);
        Assert.DoesNotContain("scan.failed", names);
        Assert.DoesNotContain("history.updated", names);
    }

    [Fact]
    public async Task HistoryGet_ReturnsShape()
    {
        var svc = Service();
        var r = Make(svc);
        Assert.Equal(JsonValueKind.Array, Result(await r.HandleAsync(Req("history.get", new { period = "1m" }))).GetProperty("points").ValueKind);

        await ScanAndCollect(r);
        var res = Result(await r.HandleAsync(Req("history.get", new { period = "1m" })));
        var point = Assert.Single(res.GetProperty("points").EnumerateArray());
        Assert.Equal(4000, point.GetProperty("usedBytes").GetInt64());
        Assert.Equal(5000, point.GetProperty("totalBytes").GetInt64());
        Assert.Equal("Manual", point.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.String, point.GetProperty("takenUtc").ValueKind);
        Assert.Equal(4000, res.GetProperty("usedBytes").GetInt64());
        Assert.Equal(1000, res.GetProperty("freeBytes").GetInt64());
        Assert.Equal(50L * 1024 * 1024 * 1024, res.GetProperty("lowSpaceThresholdBytes").GetInt64());
        Assert.Equal(JsonValueKind.Null, res.GetProperty("changeBytes").ValueKind);
        Assert.Equal(JsonValueKind.Array, res.GetProperty("growth").ValueKind);
        Assert.Equal(JsonValueKind.Null, res.GetProperty("growthFromUtc").ValueKind);
        Assert.Equal(JsonValueKind.Null, res.GetProperty("growthToUtc").ValueKind);
        Assert.Equal("Single", res.GetProperty("note").GetString());
    }

    [Fact]
    public async Task HistoryGet_Empty_HasNullValues()
    {
        var res = Result(await Make(Service()).HandleAsync(Req("history.get", new { period = "all" })));
        Assert.Equal(0, res.GetProperty("points").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, res.GetProperty("usedBytes").ValueKind);
        Assert.Equal(JsonValueKind.Null, res.GetProperty("freeBytes").ValueKind);
    }

    [Fact]
    public async Task HistoryGet_NoHistory_IsInternal() =>
        Assert.Equal("internal", ErrCode(await Make(null).HandleAsync(Req("history.get", new { period = "1m" }))));

    [Theory]
    [InlineData("2m")]
    [InlineData(null)]
    [InlineData(5)]
    public async Task HistoryGet_BadPeriod_BadRequest(object? period)
    {
        var p = period is null ? (object)new { } : new { period };
        Assert.Equal("bad_request", ErrCode(await Make(Service()).HandleAsync(Req("history.get", p))));
    }

    [Fact]
    public async Task HistoryGet_UnknownField_BadRequest() =>
        Assert.Equal("bad_request", ErrCode(await Make(Service()).HandleAsync(Req("history.get", new { period = "1m", extra = 1 }))));

    [Fact]
    public async Task AppInfo_HistoryReset_ReportedOnce()
    {
        var db = Path.Combine(_dir, "bad.db");
        File.WriteAllText(db, "this is not a sqlite database, just text padding padding padding padding");
        var r = Make(Service("bad.db"), db + ".bad");

        Assert.True(Result(await r.HandleAsync(Req("app.info", null))).GetProperty("historyReset").GetBoolean());
        Assert.False(Result(await r.HandleAsync(Req("app.info", null))).GetProperty("historyReset").GetBoolean());
    }

    [Fact]
    public async Task AppInfo_NoHistory_ResetFalse() =>
        Assert.False(Result(await Make(null).HandleAsync(Req("app.info", null))).GetProperty("historyReset").GetBoolean());
}
