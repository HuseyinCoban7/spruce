using System.Text.Json;
using PcCleaner.Core.Actions;
using PcCleaner.Core.Bridge;
using PcCleaner.Core.History;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Bridge;

/// <summary>
/// Design note 2026-12-04, E: the elevated copy's page (which runs de-elevated) sees other accounts' profiles only as their
/// root and total. Never starts the app elevated: the host is a fake, the tree is in memory.
/// </summary>
public class BridgeRouterOtherProfilesTests : IDisposable
{
    private const long Mb = 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-other-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _events = [];

    public BridgeRouterOtherProfilesTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private (BridgeRouter Router, DiskMapService Map, HistoryStore History) Make(bool elevated)
    {
        var env = new FakeEnvironmentInfo();
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var prot = new ProtectionService(env, store);
        var pers = new PersonalDataClassifier(env);
        var map = new DiskMapService();
        var historyStore = new HistoryStore(Path.Combine(_dir, "history.db"));
        var history = new HistoryService(historyStore, () => DateTime.UtcNow);
        var t = new TreeBuilder();
        // Sizes are set per folder (the builder does not add them up).
        t.Dir(@"C:\Users", 210 * Mb);
        t.Dir(@"C:\Users\u", 60 * Mb);
        t.Dir(@"C:\Users\other", 150 * Mb);
        t.Dir(@"C:\Users\u\Videos", 60 * Mb);
        t.Dir(@"C:\Users\other\SecretProject", 150 * Mb);
        t.Root.SizeBytes = 210 * Mb;
        var scan = t.Scan();
        var router = new BridgeRouter(map, new DiskActions(prot, pers, new FakeRecycleBin(), _ => true, _ => 0), prot, pers,
            new FakeAppHost { IsElevated = elevated }, () => new TreeScanner(scan), settings: store, history: history, environment: env);
        router.EventEmitted += e => { lock (_events) _events.Add(e); };
        return (router, map, historyStore);
    }

    private static string Req(string method, object? p) => JsonSerializer.Serialize(new { id = "1", method, @params = p });
    private static string ErrCode(string json) =>
        JsonDocument.Parse(json).RootElement.TryGetProperty("error", out var e) ? e.GetProperty("code").GetString()! : "none";
    private static string[] Names(string json) =>
        JsonDocument.Parse(json).RootElement.GetProperty("result").GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("name").GetString()!).ToArray();

    private async Task Scan(BridgeRouter r)
    {
        await r.HandleAsync(Req("scan.start", null));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            lock (_events)
                if (_events.Any(e => e.Contains("\"event\":\"scan.done\""))) return;
            await Task.Delay(10);
        }
        throw new TimeoutException("scan.done");
    }

    [Fact]
    public async Task Elevated_OtherProfile_IsListedAsOneNode_ButNotOpened()
    {
        var (r, _, _) = Make(elevated: true);
        await Scan(r);

        Assert.Equal(["other", "u"], Names(await r.HandleAsync(Req("disk.children", new { path = @"C:\Users" }))).Order());
        Assert.Equal("hidden", ErrCode(await r.HandleAsync(Req("disk.children", new { path = @"C:\Users\other" }))));
        Assert.Equal("hidden", ErrCode(await r.HandleAsync(Req("disk.children", new { path = @"C:\Users\OTHER\SecretProject" }))));
        Assert.Equal(["Videos"], Names(await r.HandleAsync(Req("disk.children", new { path = @"C:\Users\u" }))));
    }

    [Fact]
    public async Task Elevated_History_RecordsOtherProfilesRootOnly()
    {
        var (r, _, history) = Make(elevated: true);
        await Scan(r);

        var folders = history.Data(history.Headers()[^1].Id).Folders.Keys.ToList();
        Assert.Contains(@"C:\Users\other", folders);
        Assert.DoesNotContain(@"C:\Users\other\SecretProject", folders);
        Assert.Contains(@"C:\Users\u\Videos", folders);
    }

    [Fact]
    public async Task NormalCopy_HidesNothing()
    {
        var (r, _, _) = Make(elevated: false);
        await Scan(r);

        Assert.Equal(["SecretProject"], Names(await r.HandleAsync(Req("disk.children", new { path = @"C:\Users\other" }))));
    }
}
