using System.Diagnostics;
using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Tests.Apps;

/// <summary>Runs alone: the cleanup kills ping/cmd processes started during a test, which must not hit other tests' children.</summary>
[CollectionDefinition("RealProcesses", DisableParallelization = true)]
public class RealProcessesCollection;

[Collection("RealProcesses")]
public class ProcessLauncherTests
{
    private static string System32(string exe) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", exe);

    private static void KillStarted(string name, DateTime since)
    {
        foreach (var p in Process.GetProcessesByName(name))
        {
            try { if (p.StartTime >= since) p.Kill(); }
            catch (Exception) { /* already gone or not ours */ }
            finally { p.Dispose(); }
        }
    }

    [Fact]
    public async Task WaitForEmpty_WaitsForDetachedChild()
    {
        var dir = Directory.CreateTempSubdirectory("pcc-job-").FullName;
        var started = DateTime.Now.AddSeconds(-1);
        try
        {
            var marker = Path.Combine(dir, "marker.txt");
            using var job = new JobProcessLauncher().Start(System32("cmd.exe"),
                $"/c start \"\" /b cmd /c \"ping -n 3 127.0.0.1 >nul & echo x> {marker}\"");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await job.WaitForEmptyAsync(cts.Token);

            Assert.True(File.Exists(marker));
        }
        finally
        {
            KillStarted("ping", started);
            KillStarted("cmd", started);
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task WaitForEmpty_ReturnsExitCode()
    {
        using var job = new JobProcessLauncher().Start(System32("cmd.exe"), "/c exit 3010");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Assert.Equal(3010, await job.WaitForEmptyAsync(cts.Token));
    }

    [Fact]
    public async Task WaitForEmpty_Cancel_DoesNotKill()
    {
        var started = DateTime.Now.AddSeconds(-1);
        try
        {
            using var job = new JobProcessLauncher().Start(System32("ping.exe"), "-n 6 127.0.0.1");
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.WaitForEmptyAsync(cts.Token));

            // Still running: a second wait does not finish within a short window.
            using var again = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.WaitForEmptyAsync(again.Token));
            Assert.Contains(Process.GetProcessesByName("ping"), p =>
            {
                try { return p.StartTime >= started && !p.HasExited; } catch (Exception) { return false; }
            });
        }
        finally { KillStarted("ping", started); }
    }

    [Fact]
    public void Start_MissingExe_ThrowsWin32NotElevation()
    {
        var ex = Record.Exception(() => new JobProcessLauncher().Start(System32("no-such-file-xyz.exe"), ""));
        Assert.NotNull(ex);
        Assert.IsNotType<ElevationRequiredException>(ex);
    }
}
