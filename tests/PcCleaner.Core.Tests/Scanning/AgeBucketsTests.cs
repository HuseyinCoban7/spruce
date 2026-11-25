using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Tests.Scanning;

public class AgeBucketsTests
{
    [Theory]
    [InlineData(0, 0)] [InlineData(29, 0)] [InlineData(30, 1)] [InlineData(89, 1)] [InlineData(90, 2)]
    [InlineData(179, 2)] [InlineData(180, 3)] [InlineData(364, 3)] [InlineData(365, 4)] [InlineData(5000, 4)]
    public void Bucket_ByDays(int days, int b)
    {
        var now = new DateTime(2026, 11, 25, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(b, AgeBuckets.Bucket(now.AddDays(-days), now));
    }

    [Fact]
    public void Bucket_FutureOrInvalid_IsZero()
    {
        var now = DateTime.UtcNow;
        Assert.Equal(0, AgeBuckets.Bucket(now.AddDays(10), now));
        Assert.Equal(0, AgeBuckets.Bucket(new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc), now));
    }

    [Fact]
    public void LastUsed_TakesMax_IgnoresInvalid()
    {
        var w = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var a = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(a, AgeBuckets.LastUsed(w, a));
        Assert.Equal(w, AgeBuckets.LastUsed(w, DateTime.MinValue));
        Assert.Equal(a, AgeBuckets.LastUsed(DateTime.MinValue, a));
        Assert.Equal(DateTime.MinValue, AgeBuckets.LastUsed(DateTime.MinValue, new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void IsValid_Bounds()
    {
        Assert.False(AgeBuckets.IsValid(DateTime.MinValue));
        Assert.False(AgeBuckets.IsValid(new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.True(AgeBuckets.IsValid(new DateTime(1980, 1, 2, 0, 0, 0, DateTimeKind.Utc)));
    }
}
