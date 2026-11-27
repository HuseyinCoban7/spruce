using Microsoft.Data.Sqlite;
using PcCleaner.Core.History;

namespace PcCleaner.Core.Tests.History;

public class HistoryServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 6, 10, 12, 0, 0, DateTimeKind.Utc);
    private const long Gb = 1024L * 1024 * 1024;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-" + Guid.NewGuid());
    private string Db => Path.Combine(_dir, "history.db");

    public HistoryServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private HistoryService Service() => new(new HistoryStore(Db), () => Now);

    private static Snapshot Snap(DateTime taken, long used = 100 * Gb, SnapshotKind kind = SnapshotKind.Manual,
        string scanner = "MFT", bool elevated = true, IReadOnlyList<FolderSize>? folders = null) =>
        new(taken, @"C:\", used, 500 * Gb, used, scanner, kind, elevated, folders ?? [], [], null);

    [Fact]
    public void Record_PrunesPerRetention()
    {
        var svc = Service();
        var old = Now.AddDays(-40);   // Friday; both records share one ISO week
        svc.Record(Snap(old.Date.AddHours(10)));
        svc.Record(Snap(old.Date.AddHours(12)));
        svc.Record(Snap(Now));

        var headers = new HistoryStore(Db).Headers();
        Assert.Equal(2, headers.Count);
        Assert.Equal(old.Date.AddHours(12), headers[0].TakenUtc);
    }

    [Fact]
    public void Get_Empty_NoteSingle()
    {
        var v = Service().Get(HistoryPeriod.All, 50 * Gb);
        Assert.Empty(v.Points);
        Assert.Null(v.UsedBytes);
        Assert.Null(v.FreeBytes);
        Assert.Null(v.ChangeBytes);
        Assert.Empty(v.Growth);
        Assert.Null(v.GrowthFromUtc);
        Assert.Null(v.GrowthToUtc);
        Assert.Equal(GrowthNote.Single, v.Note);
        Assert.Equal(50 * Gb, v.LowSpaceThresholdBytes);
    }

    [Fact]
    public void Get_PeriodFiltersPoints_AndChangeIsFirstToLast()
    {
        var svc = Service();
        svc.Record(Snap(Now.AddDays(-100), used: 50 * Gb));
        svc.Record(Snap(Now.AddDays(-20), used: 80 * Gb));
        svc.Record(Snap(Now, used: 90 * Gb));

        var month = svc.Get(HistoryPeriod.Month, 50 * Gb);
        Assert.Equal(2, month.Points.Count);
        Assert.Equal(10 * Gb, month.ChangeBytes);
        Assert.Equal(90 * Gb, month.UsedBytes);
        Assert.Equal(410 * Gb, month.FreeBytes);

        var all = svc.Get(HistoryPeriod.All, 50 * Gb);
        Assert.Equal(3, all.Points.Count);
        Assert.Equal(40 * Gb, all.ChangeBytes);
    }

    [Fact]
    public void Get_UsedAndFree_ComeFromLatestRecordRegardlessOfPeriod()
    {
        var svc = Service();
        svc.Record(Snap(Now.AddDays(-100), used: 70 * Gb));
        var v = svc.Get(HistoryPeriod.Month, 50 * Gb);
        Assert.Empty(v.Points);
        Assert.Null(v.ChangeBytes);
        Assert.Equal(70 * Gb, v.UsedBytes);
        Assert.Equal(430 * Gb, v.FreeBytes);
    }

    [Fact]
    public void Get_GrowthUsesSameFamilyPair()
    {
        var svc = Service();
        var big = new FolderSize(@"C:\Big", 5 * Gb);
        svc.Record(Snap(Now.AddDays(-20), scanner: "MFT", elevated: true, folders: [new FolderSize(@"C:\Big", Gb)]));
        svc.Record(Snap(Now.AddDays(-10), scanner: "FolderWalk (MFT unavailable)", elevated: false, folders: [new FolderSize(@"C:\Big", 2 * Gb)]));
        svc.Record(Snap(Now, scanner: "FolderWalk (MFT unavailable)", elevated: false, folders: [big]));

        var v = svc.Get(HistoryPeriod.Month, 50 * Gb);
        Assert.Equal(GrowthNote.None, v.Note);
        Assert.Equal(Now.AddDays(-10), v.GrowthFromUtc);
        Assert.Equal(Now, v.GrowthToUtc);
        var row = Assert.Single(v.Growth);
        Assert.Equal(@"C:\Big", row.Path);
        Assert.Equal(3 * Gb, row.DeltaBytes);
    }

    [Fact]
    public void LastScheduled_BeforeId_SkipsCurrent()
    {
        var svc = Service();
        var first = svc.Record(Snap(Now.AddDays(-3), kind: SnapshotKind.Scheduled));
        svc.Record(Snap(Now.AddDays(-2), kind: SnapshotKind.Manual));
        var last = svc.Record(Snap(Now.AddDays(-1), kind: SnapshotKind.Scheduled));

        Assert.Equal(last, svc.LastScheduled()!.Id);
        Assert.Equal(first, svc.LastScheduled(last)!.Id);
        Assert.Null(svc.LastScheduled(first));
    }

    [Fact]
    public void TakeResetNotice_OncePerBadFile()
    {
        File.WriteAllText(Db, "this is not a sqlite database, just text padding padding padding padding");
        var svc = Service();
        var bad = Db + ".bad";

        Assert.True(svc.TakeResetNotice(bad));
        Assert.False(svc.TakeResetNotice(bad));

        File.SetLastWriteTimeUtc(bad, File.GetLastWriteTimeUtc(bad).AddMinutes(5));
        Assert.True(svc.TakeResetNotice(bad));
        Assert.False(svc.TakeResetNotice(bad));
    }

    [Fact]
    public void TakeResetNotice_HealthyStoreWithoutBadFile_False()
    {
        Assert.False(Service().TakeResetNotice(Db + ".bad"));
    }

    [Theory]
    [InlineData("1m", HistoryPeriod.Month)]
    [InlineData("3m", HistoryPeriod.Quarter)]
    [InlineData("1y", HistoryPeriod.Year)]
    [InlineData("all", HistoryPeriod.All)]
    public void Periods_TryParse_Valid(string s, HistoryPeriod expected)
    {
        Assert.True(HistoryPeriods.TryParse(s, out var p));
        Assert.Equal(expected, p);
    }

    [Theory]
    [InlineData("2m")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("ALL")]
    public void Periods_TryParse_Invalid(string? s) => Assert.False(HistoryPeriods.TryParse(s, out _));
}
