using PcCleaner.Core.History;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Notifications;
using PcCleaner.Core.Settings;

namespace PcCleaner.Core.Tests.Notifications;

public class TriggerEvaluatorTests
{
    private const long Gb = 1024L * 1024 * 1024;
    private static readonly DateTime T = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Snapshot Cur(long usedGb, long totalGb = 1000, IReadOnlyList<ProgramUsage>? programs = null, DateTime? at = null) =>
        new(at ?? T, @"C:\", usedGb * Gb, totalGb * Gb, usedGb * Gb, "MFT", SnapshotKind.Scheduled, false, [], [], programs);

    private static SnapshotHeader Prev(long usedGb, long totalGb = 1000, DateTime? at = null) =>
        new(1, at ?? T.AddDays(-1), usedGb * Gb, totalGb * Gb, "MFT", SnapshotKind.Scheduled, false);

    private static AppSettings Off() => new() { NotifyGrowth = false, NotifyLowSpace = false, NotifyUnusedApps = false };

    private static TriggerInput In(Snapshot cur, SnapshotHeader? prev = null, IReadOnlyList<ProgramUsage>? prevPrograms = null,
        IReadOnlyList<GrowthRow>? growth = null, AppSettings? s = null, bool notified = false) =>
        new(cur, prev, prevPrograms, growth ?? [], s ?? new AppSettings(), notified, T);

    // ---- Growth ----

    [Fact]
    public void Growth_AboveThreshold_ToastWithTopFolder()
    {
        var s = new AppSettings { NotifyLowSpace = false, NotifyUnusedApps = false, GrowthThresholdGb = 10 };
        var r = TriggerEvaluator.Evaluate(In(Cur(111), Prev(100), growth: [new GrowthRow(@"C:\Users", 4 * Gb)], s: s));
        var m = Assert.Single(r.Toasts);
        Assert.Equal(TriggerKind.Growth, m.Kind);
        Assert.Equal("Disk 11,0 GB büyüdü", m.Title);
        Assert.Equal(NotificationText.GrowthBody(new GrowthRow(@"C:\Users", 4 * Gb)), m.Body);
        Assert.Equal(Screens.History, m.Screen);
    }

    [Fact]
    public void Growth_ExactlyThreshold_NoToast()
    {
        var s = new AppSettings { NotifyLowSpace = false, NotifyUnusedApps = false, GrowthThresholdGb = 10 };
        Assert.Empty(TriggerEvaluator.Evaluate(In(Cur(110), Prev(100), s: s)).Toasts);
    }

    [Fact]
    public void Growth_NoPrevious_NoToast()
    {
        var s = new AppSettings { NotifyLowSpace = false, NotifyUnusedApps = false };
        Assert.Empty(TriggerEvaluator.Evaluate(In(Cur(500), null, s: s)).Toasts);
    }

    [Fact]
    public void Growth_NoRows_BodySaysDetailsInHistory()
    {
        var s = new AppSettings { NotifyLowSpace = false, NotifyUnusedApps = false };
        var m = Assert.Single(TriggerEvaluator.Evaluate(In(Cur(120), Prev(100), s: s)).Toasts);
        Assert.Equal("Ayrıntılar Geçmiş'te", m.Body);
    }

    [Fact]
    public void Growth_Disabled_NoToast()
    {
        Assert.Empty(TriggerEvaluator.Evaluate(In(Cur(200), Prev(100), s: Off())).Toasts);
    }

    // ---- Low space ----

    private static AppSettings LowOnly() => new() { NotifyGrowth = false, NotifyUnusedApps = false, LowSpaceThresholdGb = 50 };

    [Fact]
    public void LowSpace_FirstTime_ToastAndFlagSet()
    {
        var r = TriggerEvaluator.Evaluate(In(Cur(953), s: LowOnly()));
        var m = Assert.Single(r.Toasts);
        Assert.Equal(TriggerKind.LowSpace, m.Kind);
        Assert.Equal("Boş alan 47,0 GB'a düştü", m.Title);
        Assert.Equal("C: sürücüsünde eşik 50 GB", m.Body);
        Assert.Equal(Screens.History, m.Screen);
        Assert.True(r.LowSpaceNotified);
    }

    [Fact]
    public void LowSpace_AlreadyNotified_NoToastFlagStays()
    {
        var r = TriggerEvaluator.Evaluate(In(Cur(953), s: LowOnly(), notified: true));
        Assert.Empty(r.Toasts);
        Assert.True(r.LowSpaceNotified);
    }

    [Fact]
    public void LowSpace_BackAbove_FlagCleared()
    {
        var r = TriggerEvaluator.Evaluate(In(Cur(900), s: LowOnly(), notified: true));
        Assert.Empty(r.Toasts);
        Assert.False(r.LowSpaceNotified);
    }

    [Fact]
    public void LowSpace_Disabled_NoToast()
    {
        var r = TriggerEvaluator.Evaluate(In(Cur(953), s: Off()));
        Assert.Empty(r.Toasts);
        Assert.False(r.LowSpaceNotified);
    }

    // ---- Unused ----

    private static AppSettings UnusedOnly() => new() { NotifyGrowth = false, NotifyLowSpace = false, StaleThresholdMonths = 6 };

    [Fact]
    public void Unused_NewlyStale_Toast()
    {
        var prevT = T.AddDays(-10);
        var progs = new[]
        {
            new ProgramUsage("a", "A", T.AddDays(-185)),
            new ProgramUsage("b", "B", T.AddDays(-400)),
        };
        var cur = new[]
        {
            progs[0], progs[1],
            new ProgramUsage("c", "C", T.AddDays(-300)),
        };
        var r = TriggerEvaluator.Evaluate(In(Cur(100, programs: cur), Prev(100, at: prevT), prevPrograms: progs, s: UnusedOnly()));
        var m = Assert.Single(r.Toasts);
        Assert.Equal(TriggerKind.UnusedApps, m.Kind);
        Assert.Equal("1 program uzun süredir açılmadı", m.Title);
        Assert.Equal("A", m.Body);
        Assert.Equal(Screens.Apps, m.Screen);
    }

    [Fact]
    public void Unused_UnknownPrograms_NoToast()
    {
        var progs = new[] { new ProgramUsage("a", "A", T.AddDays(-185)) };
        Assert.Empty(TriggerEvaluator.Evaluate(In(Cur(100, programs: null), Prev(100, at: T.AddDays(-10)), prevPrograms: progs, s: UnusedOnly())).Toasts);
        Assert.Empty(TriggerEvaluator.Evaluate(In(Cur(100, programs: progs), Prev(100, at: T.AddDays(-10)), prevPrograms: null, s: UnusedOnly())).Toasts);
    }

    // ---- Combined ----

    [Fact]
    public void AllThree_InOrder()
    {
        var progs = new[] { new ProgramUsage("a", "A", T.AddDays(-185)) };
        var r = TriggerEvaluator.Evaluate(In(Cur(953, programs: progs), Prev(900, at: T.AddDays(-10)), prevPrograms: progs));
        Assert.Equal([TriggerKind.Growth, TriggerKind.LowSpace, TriggerKind.UnusedApps], r.Toasts.Select(t => t.Kind));
    }

    // ---- IsUnused ----

    [Fact]
    public void IsUnused_NullIsNeverUnused() => Assert.False(TriggerEvaluator.IsUnused(null, 6, T));

    [Fact]
    public void IsUnused_ExactlyThreshold_True()
    {
        Assert.True(TriggerEvaluator.IsUnused(T.AddDays(-180), 6, T));
        Assert.False(TriggerEvaluator.IsUnused(T.AddDays(-179), 6, T));
    }
}
