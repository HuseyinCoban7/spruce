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

    [Theory]
    [InlineData(true, "--scan-headless")]
    [InlineData(false, "--scan-headless=1")]
    [InlineData(false, "-scan-headless")]
    public void IsHeadless_ExactFlagOnly(bool expected, string arg) =>
        Assert.Equal(expected, StartupArgs.IsHeadless([arg]));

    [Fact]
    public void IsHeadless_NoArgs_False() => Assert.False(StartupArgs.IsHeadless([]));

    [Theory]
    [InlineData("pccleaner:gecmis", "gecmis")]
    [InlineData("PCCLEANER:GECMIS/", "gecmis")]
    [InlineData("pccleaner:uygulamalar", "uygulamalar")]
    public void TryGetScreen_AcceptsAllowListed(string arg, string expected)
    {
        Assert.True(StartupArgs.TryGetScreen([arg], out var screen));
        Assert.Equal(expected, screen);
        Assert.True(StartupArgs.TryGetScreen(["--x", arg, "--y"], out screen));
        Assert.Equal(expected, screen);
    }

    [Theory]
    [InlineData("pccleaner:")]
    [InlineData("pccleaner:gecmis?x=1")]
    [InlineData("pccleaner:gecmis/x")]
    [InlineData("pccleaner://gecmis")]
    [InlineData("pccleaner:../")]
    [InlineData("pccleaner:%67ecmis")]
    [InlineData("pccleaner:ayarlar")]
    [InlineData("gecmis")]
    public void TryGetScreen_RejectsEverythingOutsideAllowList(string arg)
    {
        Assert.False(StartupArgs.TryGetScreen([arg], out var screen));
        Assert.Equal("", screen);
    }

    [Fact]
    public void TryGetScreen_RejectsOverlongArgument() =>
        Assert.False(StartupArgs.TryGetScreen(["pccleaner:" + new string('a', 60)], out _));

    /// <summary>A protocol launch (pccleaner:…) carries a URL from outside; no other flag on that command line is honoured.</summary>
    [Theory]
    [InlineData("pccleaner:gecmis")]
    [InlineData("PCCleaner:x")]
    [InlineData("pccleaner:")]
    public void ProtocolArgument_DisablesOtherFlags(string protocolArg)
    {
        string[] args = [protocolArg, "--scan-headless", "--user-sid", "S-1-5-21-1-2-3-1001", "--wait-pid", "7"];

        Assert.False(StartupArgs.IsHeadless(args));
        Assert.False(StartupArgs.TryGetUserSid(args, out var sid));
        Assert.Equal("", sid);
        Assert.False(StartupArgs.TryGetWaitPid(args, out var pid));
        Assert.Equal(0, pid);

        string[] after = ["--scan-headless", "--user-sid", "S-1-5-21-1-2-3-1001", "--wait-pid", "7", protocolArg];
        Assert.False(StartupArgs.IsHeadless(after));
        Assert.False(StartupArgs.TryGetUserSid(after, out _));
        Assert.False(StartupArgs.TryGetWaitPid(after, out _));
    }

    [Fact]
    public void IsUninstallCleanup_ExactFlagOnly()
    {
        Assert.True(StartupArgs.IsUninstallCleanup(["--uninstall-cleanup"]));
        Assert.False(StartupArgs.IsUninstallCleanup(["--uninstall-cleanup=1"]));
        Assert.False(StartupArgs.IsUninstallCleanup([]));
    }

    [Fact]
    public void IsUninstallCleanup_IgnoredForProtocolLaunch() =>
        Assert.False(StartupArgs.IsUninstallCleanup(["pccleaner:gecmis", "--uninstall-cleanup"]));

    [Fact]
    public void IsUninstallDeleteData_OnlyWithTheCleanupFlag()
    {
        Assert.True(StartupArgs.IsUninstallDeleteData(["--uninstall-cleanup", "--delete-data"]));
        Assert.False(StartupArgs.IsUninstallDeleteData(["--uninstall-cleanup"]));
        Assert.False(StartupArgs.IsUninstallDeleteData(["--delete-data"]));
        Assert.False(StartupArgs.IsUninstallDeleteData(["--uninstall-cleanup", "--delete-data=1"]));
        Assert.False(StartupArgs.IsUninstallDeleteData(["pccleaner:gecmis", "--uninstall-cleanup", "--delete-data"]));
    }
}
