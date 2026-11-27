using Microsoft.Data.Sqlite;
using PcCleaner.Core.History;

namespace PcCleaner.Core.Tests.History;

public class HistoryStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-" + Guid.NewGuid());
    private string Db => Path.Combine(_dir, "history.db");

    public HistoryStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private static Snapshot Make(DateTime takenUtc, IReadOnlyList<FolderSize>? folders = null,
        IReadOnlyList<string>? skipped = null, IReadOnlyList<ProgramUsage>? programs = null) =>
        new(takenUtc, "C:", 700, 1000, 650, "MFT", SnapshotKind.Manual, true,
            folders ?? [new FolderSize(@"C:\Users", 400)], skipped ?? [], programs);

    [Fact]
    public void Add_ThenRead_RoundTrips()
    {
        var store = new HistoryStore(Db);
        var taken = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        var snap = new Snapshot(taken, "C:", 700, 1000, 650, "FolderWalk (MFT unavailable)",
            SnapshotKind.Scheduled, false,
            [new FolderSize(@"C:\Users", 400), new FolderSize(@"C:\Windows", 250)],
            [@"C:\System Volume Information"],
            [new ProgramUsage("k1", "App One", taken), new ProgramUsage("k2", "App Two", null)]);

        var id = store.Add(snap);

        var h = Assert.Single(store.Headers());
        Assert.Equal(id, h.Id);
        Assert.Equal(taken, h.TakenUtc);
        Assert.Equal(DateTimeKind.Utc, h.TakenUtc.Kind);
        Assert.Equal(700, h.UsedBytes);
        Assert.Equal(1000, h.TotalBytes);
        Assert.Equal(300, h.FreeBytes);
        Assert.Equal("FolderWalk (MFT unavailable)", h.ScannerName);
        Assert.Equal(ScannerFamily.FolderWalk, h.Family);
        Assert.Equal(SnapshotKind.Scheduled, h.Kind);
        Assert.False(h.Elevated);

        var data = store.Data(id);
        Assert.Equal(400, data.Folders[@"c:\users"]);
        Assert.Equal(250, data.Folders[@"C:\WINDOWS"]);
        Assert.Equal([@"C:\System Volume Information"], data.SkippedPaths);

        var programs = store.Programs(id)!;
        Assert.Equal(2, programs.Count);
        Assert.Equal(taken, programs.Single(p => p.Key == "k1").LastUsedUtc);
        Assert.Equal(DateTimeKind.Utc, programs.Single(p => p.Key == "k1").LastUsedUtc!.Value.Kind);
        Assert.Null(programs.Single(p => p.Key == "k2").LastUsedUtc);
    }

    [Fact]
    public void Add_UnknownPrograms_ReadsNull()
    {
        var store = new HistoryStore(Db);
        var unknown = store.Add(Make(DateTime.UtcNow, programs: null));
        var empty = store.Add(Make(DateTime.UtcNow, programs: []));

        Assert.Null(store.Programs(unknown));
        var list = store.Programs(empty);
        Assert.NotNull(list);
        Assert.Empty(list);
    }

    [Fact]
    public void Headers_SinceFilters_AndOrdersAscending()
    {
        var store = new HistoryStore(Db);
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        store.Add(Make(t0.AddDays(2)));
        store.Add(Make(t0));
        store.Add(Make(t0.AddDays(1)));

        var all = store.Headers();
        Assert.Equal([t0, t0.AddDays(1), t0.AddDays(2)], all.Select(h => h.TakenUtc));

        var since = store.Headers(t0.AddDays(1));
        Assert.Equal([t0.AddDays(1), t0.AddDays(2)], since.Select(h => h.TakenUtc));
    }

    [Fact]
    public void Delete_RemovesRowsAndOrphanPaths()
    {
        var store = new HistoryStore(Db);
        var shared = new FolderSize(@"C:\Shared", 1);
        var a = store.Add(Make(DateTime.UtcNow, [shared, new FolderSize(@"C:\OnlyA", 2)], [@"C:\SkipA"]));
        var b = store.Add(Make(DateTime.UtcNow, [shared, new FolderSize(@"C:\OnlyB", 3)], programs: [new ProgramUsage("k", "n", null)]));
        Assert.Equal(4, store.PathCount());

        store.Delete([a]);

        Assert.Equal(2, store.PathCount());
        var h = Assert.Single(store.Headers());
        Assert.Equal(b, h.Id);
        Assert.Equal(2, store.Data(b).Folders.Count);

        store.Delete([b]);
        Assert.Equal(0, store.PathCount());
        Assert.Empty(store.Headers());
    }

    [Fact]
    public void State_SetGetClear()
    {
        var store = new HistoryStore(Db);
        Assert.Null(store.GetState("k"));
        store.SetState("k", "v1");
        Assert.Equal("v1", store.GetState("k"));
        store.SetState("k", "v2");
        Assert.Equal("v2", store.GetState("k"));
        store.SetState("k", null);
        Assert.Null(store.GetState("k"));
    }

    [Fact]
    public void CorruptFile_MovedToBad_AndFreshDbWorks()
    {
        var junk = new byte[4096];
        new Random(1).NextBytes(junk);
        File.WriteAllBytes(Db, junk);

        var store = new HistoryStore(Db);

        Assert.True(store.ResetFromCorrupt);
        Assert.True(File.Exists(Db + ".bad"));
        Assert.Equal(junk, File.ReadAllBytes(Db + ".bad"));
        store.Add(Make(DateTime.UtcNow));
        Assert.Single(store.Headers());
    }

    [Fact]
    public void HealthyFile_ResetFromCorruptIsFalse()
    {
        var store = new HistoryStore(Db);
        store.Add(Make(DateTime.UtcNow));
        Assert.False(new HistoryStore(Db).ResetFromCorrupt);
        Assert.False(File.Exists(Db + ".bad"));
    }

    [Fact]
    public void Constructor_DoesNotTouchDisk()
    {
        var store = new HistoryStore(Path.Combine(_dir, "sub", "h.db"));
        Assert.False(Directory.Exists(Path.Combine(_dir, "sub")));
        Assert.Empty(store.Headers());
        Assert.True(File.Exists(Path.Combine(_dir, "sub", "h.db")));
    }

    [Fact]
    public void FutureSchemaVersion_Throws()
    {
        using (var c = new SqliteConnection($"Data Source={Db};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version=2";
            cmd.ExecuteNonQuery();
        }

        Assert.Throws<NotSupportedException>(() => new HistoryStore(Db).Headers());
    }

    /// <summary>
    /// First use of an existing database only reads the schema version: it must not wait for a writer (another
    /// process recording a snapshot) to finish.
    /// </summary>
    [Fact]
    public void FirstUse_ExistingSchema_DoesNotWaitForWriter()
    {
        new HistoryStore(Db).Add(Make(DateTime.UtcNow));

        using var writer = new SqliteConnection($"Data Source={Db};Pooling=False");
        writer.Open();
        using (var busy = writer.CreateCommand())
        {
            busy.CommandText = "BEGIN IMMEDIATE";
            busy.ExecuteNonQuery();
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var headers = new HistoryStore(Db).Headers();
        watch.Stop();

        Assert.Single(headers);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"first use waited {watch.Elapsed}");
    }

    [Fact]
    public void Add_TwoStoresConcurrently_BothSucceed()
    {
        var a = new HistoryStore(Db);
        var b = new HistoryStore(Db);

        Parallel.For(0, 20, i =>
            (i % 2 == 0 ? a : b).Add(Make(DateTime.UtcNow.AddSeconds(i),
                [new FolderSize($@"C:\F{i}", i), new FolderSize(@"C:\Common", 1)])));

        Assert.Equal(20, a.Headers().Count);
        Assert.Equal(21, a.PathCount());
    }
}
