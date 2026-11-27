using Microsoft.Data.Sqlite;
using PcCleaner.Core.Apps;
using PcCleaner.Core.History;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Notifications;
using PcCleaner.Core.Scanning;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Hosting;

public class HeadlessScanTests : IDisposable
{
    private const long Gib = 1024L * 1024 * 1024;
    private const long Total = 500 * Gib;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-headless-" + Guid.NewGuid().ToString("N"));
    private readonly FakeNotifier _notifier = new();
    private DateTime _now = new(2026, 11, 27, 10, 0, 0, DateTimeKind.Utc);

    public HeadlessScanTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private string Db => Path.Combine(_dir, "gecmis.db");
    private string LogPath => Path.Combine(_dir, "Kayitlar", "sessiz-tarama.log");
    private string LogText => File.Exists(LogPath) ? File.ReadAllText(LogPath) : "";

    private HistoryService History(string? db = null) => new(new HistoryStore(db ?? Db), () => _now);

    private HeadlessScan Scan(long free, IDiskScanner? scanner = null, Func<IReadOnlyList<AppRecord>?>? apps = null,
                              HistoryService? history = null, bool elevated = false) =>
        new(() => scanner ?? new FakeScanner(), @"C:\", () => (free, Total), apps ?? (() => []),
            history ?? History(), () => new AppSettings(), _notifier, elevated, new RollingLog(LogPath), () => _now);

    [Fact]
    public async Task Run_Success_RecordsScheduledSnapshot_ReturnsOk()
    {
        var code = await Scan(free: 300 * Gib, elevated: true).RunAsync(CancellationToken.None);

        Assert.Equal(HeadlessExit.Ok, code);
        var h = Assert.Single(new HistoryStore(Db).Headers());
        Assert.Equal(SnapshotKind.Scheduled, h.Kind);
        Assert.True(h.Elevated);
        Assert.Equal(200 * Gib, h.UsedBytes);
        Assert.Equal(Total, h.TotalBytes);
        Assert.Equal("fake", h.ScannerName);
        Assert.Equal(_now, h.TakenUtc);
        Assert.NotNull(new HistoryStore(Db).Programs(h.Id));
        Assert.Empty(_notifier.Shown);
        Assert.Contains("fake", LogText);
    }

    [Fact]
    public async Task Run_ScanThrows_ReturnsScanFailed_NothingRecorded_Logged()
    {
        var code = await Scan(free: 300 * Gib, scanner: new FakeScanner(fail: new IOException("disk gone")))
            .RunAsync(CancellationToken.None);

        Assert.Equal(HeadlessExit.ScanFailed, code);
        Assert.Empty(new HistoryStore(Db).Headers());
        Assert.Empty(_notifier.Shown);
        Assert.Contains("disk gone", LogText);
    }

    [Fact]
    public async Task Run_StoreFails_ReturnsSaveFailed()
    {
        var file = Path.Combine(_dir, "not-a-folder");
        File.WriteAllText(file, "x");
        var broken = History(Path.Combine(file, "gecmis.db"));   // a database under a file cannot be opened

        var code = await Scan(free: 300 * Gib, history: broken).RunAsync(CancellationToken.None);

        Assert.Equal(HeadlessExit.SaveFailed, code);
        Assert.Empty(_notifier.Shown);
        Assert.NotEqual("", LogText);
    }

    [Fact]
    public async Task Run_SecondRunWithGrowth_ShowsGrowthToast()
    {
        Assert.Equal(HeadlessExit.Ok, await Scan(free: 300 * Gib).RunAsync(CancellationToken.None));
        _now = _now.AddDays(1);
        Assert.Equal(HeadlessExit.Ok, await Scan(free: 288 * Gib).RunAsync(CancellationToken.None));

        var toast = Assert.Single(_notifier.Shown);
        Assert.Equal(TriggerKind.Growth, toast.Kind);
        Assert.Equal(2, new HistoryStore(Db).Headers().Count);
    }

    /// <summary>Scans C:\ with one big folder, C:\Windows, of the given size, under the given scanner name.</summary>
    private sealed class SizedScanner(string name, long windowsBytes) : IDiskScanner
    {
        public string Name => name;

        public Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
        {
            var root = new DirNode { Name = "C:", FullPath = @"C:\", SizeBytes = windowsBytes };
            root.Children.Add(new DirNode { Name = "Windows", FullPath = @"C:\Windows", Parent = root, SizeBytes = windowsBytes });
            return Task.FromResult(new ScanResult(root, [], TimeSpan.Zero, name));
        }
    }

    /// <summary>
    /// Folder growth is only named when the previous scheduled snapshot came from the same scanner family at the same
    /// elevation; otherwise the growth toast still fires (it compares used space) but names no folder.
    /// </summary>
    [Theory]
    [InlineData("MFT", true, "MFT", true, true)]
    [InlineData("MFT", true, "FolderWalk", true, false)]
    [InlineData("MFT", true, "MFT", false, false)]
    [InlineData("FolderWalk", false, "FolderWalk", true, false)]
    public async Task Run_GrowthToast_NamesFolderOnlyForSameFamilyAndElevation(
        string firstScanner, bool firstElevated, string secondScanner, bool secondElevated, bool namesFolder)
    {
        Assert.Equal(HeadlessExit.Ok, await Scan(free: 300 * Gib, scanner: new SizedScanner(firstScanner, 10 * Gib),
            elevated: firstElevated).RunAsync(CancellationToken.None));
        _now = _now.AddDays(1);
        Assert.Equal(HeadlessExit.Ok, await Scan(free: 280 * Gib, scanner: new SizedScanner(secondScanner, 30 * Gib),
            elevated: secondElevated).RunAsync(CancellationToken.None));

        var toast = Assert.Single(_notifier.Shown);
        Assert.Equal(TriggerKind.Growth, toast.Kind);
        Assert.Equal(namesFolder ? @"En çok: C:\Windows (+20,0 GB)" : "Ayrıntılar Geçmiş'te", toast.Body);
    }

    [Fact]
    public async Task Run_LowSpaceToastNotShown_FlagNotPersisted_RetriedNextRun()
    {
        _notifier.Result = false;
        Assert.Equal(HeadlessExit.Ok, await Scan(free: 20 * Gib).RunAsync(CancellationToken.None));
        Assert.Null(History().GetState("lowSpaceNotified"));

        _notifier.Result = true;
        _now = _now.AddDays(1);
        Assert.Equal(HeadlessExit.Ok, await Scan(free: 20 * Gib).RunAsync(CancellationToken.None));

        Assert.Equal([TriggerKind.LowSpace, TriggerKind.LowSpace], _notifier.Shown.Select(t => t.Kind));
        Assert.Equal("1", History().GetState("lowSpaceNotified"));
    }

    [Fact]
    public async Task Run_CorruptHistory_ResetLogged()
    {
        var junk = new byte[4096];
        new Random(1).NextBytes(junk);
        File.WriteAllBytes(Db, junk);

        Assert.Equal(HeadlessExit.Ok, await Scan(free: 300 * Gib).RunAsync(CancellationToken.None));

        Assert.True(File.Exists(Db + ".bad"));
        Assert.Single(LogText.Split('\n'), l => l.Contains("gecmis.db.bad"));
    }

    [Fact]
    public async Task Run_HealthyHistory_NoResetLine()
    {
        Assert.Equal(HeadlessExit.Ok, await Scan(free: 300 * Gib).RunAsync(CancellationToken.None));

        Assert.DoesNotContain(".bad", LogText);
    }

    [Fact]
    public async Task Run_LowSpace_FlagPersistsAcrossRuns()
    {
        Assert.Equal(HeadlessExit.Ok, await Scan(free: 20 * Gib).RunAsync(CancellationToken.None));
        _now = _now.AddDays(1);
        Assert.Equal(HeadlessExit.Ok, await Scan(free: 20 * Gib).RunAsync(CancellationToken.None));

        var toast = Assert.Single(_notifier.Shown);
        Assert.Equal(TriggerKind.LowSpace, toast.Kind);
        Assert.Equal("1", History().GetState("lowSpaceNotified"));
    }

    [Fact]
    public async Task Run_SpaceRecovered_ClearsLowSpaceFlag()
    {
        Assert.Equal(HeadlessExit.Ok, await Scan(free: 20 * Gib).RunAsync(CancellationToken.None));
        _now = _now.AddDays(1);
        Assert.Equal(HeadlessExit.Ok, await Scan(free: 300 * Gib).RunAsync(CancellationToken.None));

        Assert.Null(History().GetState("lowSpaceNotified"));
    }

    [Fact]
    public async Task Run_AppsThrow_ProgramsUnknown_StillOk()
    {
        var code = await Scan(free: 300 * Gib, apps: () => throw new InvalidOperationException("registry locked"))
            .RunAsync(CancellationToken.None);

        Assert.Equal(HeadlessExit.Ok, code);
        var h = Assert.Single(new HistoryStore(Db).Headers());
        Assert.Null(new HistoryStore(Db).Programs(h.Id));
        Assert.Contains("registry locked", LogText);
    }

    [Fact]
    public async Task Run_NotifierFails_Logged_StillOk()
    {
        _notifier.Result = false;

        var code = await Scan(free: 20 * Gib).RunAsync(CancellationToken.None);

        Assert.Equal(HeadlessExit.Ok, code);
        Assert.Single(_notifier.Shown);
        Assert.Contains(nameof(TriggerKind.LowSpace), LogText);
    }
}
