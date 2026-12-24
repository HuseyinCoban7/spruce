using PcCleaner.Core.Hosting;

namespace PcCleaner.Core.Tests.Hosting;

public class RestartLimitTests
{
    private DateTime _now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Allows_UpToTheLimitWithinTheWindow_ThenRefuses()
    {
        var limit = new RestartLimit(3, TimeSpan.FromMinutes(1), () => _now);

        Assert.True(limit.TryUse());
        Assert.True(limit.TryUse());
        Assert.True(limit.TryUse());
        Assert.False(limit.TryUse());
    }

    [Fact]
    public void OldUsesLeaveTheWindow()
    {
        var limit = new RestartLimit(2, TimeSpan.FromMinutes(1), () => _now);
        Assert.True(limit.TryUse());
        _now = _now.AddSeconds(40);
        Assert.True(limit.TryUse());
        Assert.False(limit.TryUse());

        _now = _now.AddSeconds(21); // the first use is 61 seconds old, the second 21

        Assert.True(limit.TryUse());
        Assert.False(limit.TryUse());
    }
}
