using System.Diagnostics;
using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Tests.Apps;

public class ProcessLauncherTests
{
    private static string System32(string exe) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", exe);

    [Fact]
    public async Task WaitForEmpty_WaitsForDetachedChild()
    {
        var dir = Directory.CreateTempSubdirectory("pcc job ").FullName;
        try
        {
            var marker = Path.Combine(dir, "marker.txt");
            using var job = new JobProcessLauncher().Start(System32("cmd.exe"),
                $"/c start \"\" /b cmd /c \"ping -n 3 127.0.0.1 >nul & echo x> \"{marker}\"\"");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await job.WaitForEmptyAsync(cts.Token);

            Assert.True(File.Exists(marker));
        }
        finally
        {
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
        var job = (JobProcessLauncher.JobHandle)new JobProcessLauncher().Start(System32("ping.exe"), "-n 6 127.0.0.1");
        using var root = Process.GetProcessById(job.ProcessId);
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.WaitForEmptyAsync(cts.Token));
            Assert.False(root.HasExited);
        }
        finally
        {
            try { root.Kill(); } catch (Exception) { /* already gone */ }
            job.Dispose();
        }
    }

    [Fact]
    public void Start_MissingExe_ThrowsFileNotFound()
    {
        var ex = Assert.Throws<System.ComponentModel.Win32Exception>(
            () => new JobProcessLauncher().Start(System32("no-such-file-xyz.exe"), ""));
        Assert.Equal(2, ex.NativeErrorCode);
    }
}
