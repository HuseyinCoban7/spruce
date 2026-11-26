using PcCleaner.Core.Hosting;

namespace PcCleaner.Core.Tests.Hosting;

public class StartupArgsTests
{
    [Fact]
    public void Parses_wait_pid()
    {
        Assert.True(StartupArgs.TryGetWaitPid(["--wait-pid", "1234"], out var pid));
        Assert.Equal(1234, pid);
    }

    [Theory]
    [InlineData]
    [InlineData("--wait-pid")]
    [InlineData("--wait-pid", "abc")]
    [InlineData("--wait-pid", "0")]
    [InlineData("--wait-pid", "-5")]
    [InlineData("--other", "12")]
    public void Rejects_missing_or_malformed(params string[] args)
    {
        Assert.False(StartupArgs.TryGetWaitPid(args, out var pid));
        Assert.Equal(0, pid);
    }

    [Fact]
    public void Finds_flag_after_other_args()
    {
        Assert.True(StartupArgs.TryGetWaitPid(["x", "--wait-pid", "7"], out var pid));
        Assert.Equal(7, pid);
    }

    [Fact]
    public void Parses_user_sid()
    {
        Assert.True(StartupArgs.TryGetUserSid(["--wait-pid", "7", "--user-sid", "S-1-5-21-1-2-3-1001"], out var sid));
        Assert.Equal("S-1-5-21-1-2-3-1001", sid);
    }

    [Theory]
    [InlineData]
    [InlineData("--user-sid")]
    [InlineData("--user-sid", "S-1-5-21-1-2-3-1001; rm")]
    [InlineData("--user-sid", "S-1-5-21-1-2-3-1001\n")]
    [InlineData("--user-sid", "S-1-5")]
    [InlineData("--user-sid", "S-1-5-")]
    [InlineData("--user-sid", "s-1-5-21")]
    [InlineData("--user-sid", "")]
    [InlineData("--other", "S-1-5-21-1-2-3-1001")]
    public void Rejects_missing_or_malformed_sid(params string[] args)
    {
        Assert.False(StartupArgs.TryGetUserSid(args, out var sid));
        Assert.Equal("", sid);
    }
}
