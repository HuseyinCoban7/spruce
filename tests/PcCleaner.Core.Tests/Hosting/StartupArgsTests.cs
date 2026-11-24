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
}
