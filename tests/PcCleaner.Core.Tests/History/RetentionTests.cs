using PcCleaner.Core.History;

namespace PcCleaner.Core.Tests.History;

public class RetentionTests
{
    private static readonly DateTime Now = new(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);

    private static SnapshotHeader H(long id, DateTime taken, SnapshotKind kind) =>
        new(id, taken, 0, 0, "MFT", kind, false);

    [Fact]
    public void Retention_KeepsEverythingWithin30Days()
    {
        var all = Enumerable.Range(0, 30).Select(i => H(i, Now.AddDays(-i), SnapshotKind.Manual)).ToList();
        Assert.Empty(Retention.ToDelete(all, Now));
    }

    [Fact]
    public void Retention_OlderThan30Days_KeepsLastPerIsoWeek_AndLastScheduledPerWeek()
    {
        var day = Now.Date.AddDays(-40); // 2026-10-18, a Sunday: fixed single ISO week
        var all = new[]
        {
            H(1, day.AddHours(10), SnapshotKind.Manual),
            H(2, day.AddHours(11), SnapshotKind.Scheduled),
            H(3, day.AddHours(12), SnapshotKind.Manual),
        };

        Assert.Equal([1L], Retention.ToDelete(all, Now));
    }

    [Fact]
    public void Retention_OlderThanTwoYears_Deleted_ExceptLatestScheduled()
    {
        var old = Now.AddDays(-800);
        var all = new[]
        {
            H(1, old, SnapshotKind.Scheduled),
            H(2, old, SnapshotKind.Manual),
        };

        Assert.Equal([2L], Retention.ToDelete(all, Now));
    }
}
