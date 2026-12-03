using PcCleaner.Core.Hosting;
using PcCleaner.Core.Notifications;
using PcCleaner.Core.Scheduling;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Hosting;

public class UninstallCleanupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-uninst-" + Guid.NewGuid().ToString("N"));
    private readonly TestRegistryKey _reg = new();
    private readonly FakeTaskScheduler _tasks = new();

    public void Dispose()
    {
        _reg.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private string LogPath => Path.Combine(_dir, "Kayitlar", "kaldirma.log");

    private NotificationRegistration Registered()
    {
        var reg = new NotificationRegistration(_reg.Key, @"C:\x\PcCleaner.App.exe", @"C:\x\notify.png");
        reg.Register();
        return reg;
    }

    private bool KeysExist()
    {
        using var aumid = _reg.Key.OpenSubKey(@"AppUserModelId\" + NotificationRegistration.Aumid);
        using var proto = _reg.Key.OpenSubKey(NotificationRegistration.Scheme);
        return aumid is not null || proto is not null;
    }

    [Fact]
    public void Run_DeletesTaskAndUnregisters_ReturnsZero()
    {
        _tasks.State = new TaskState(TaskPresence.Registered, "<x/>");
        var reg = Registered();
        Assert.True(KeysExist());

        var code = new UninstallCleanup(_tasks, reg, new RollingLog(LogPath)).Run();

        Assert.Equal(0, code);
        Assert.Equal(TaskPresence.Absent, _tasks.State.Presence);
        Assert.False(KeysExist());
    }

    [Fact]
    public void Run_NoTask_StillUnregisters()
    {
        var reg = Registered();

        var code = new UninstallCleanup(_tasks, reg, new RollingLog(LogPath)).Run();

        Assert.Equal(0, code);
        Assert.False(KeysExist());
    }

    [Fact]
    public void Run_TaskDeleteFails_StillUnregistersAndReturnsZero()
    {
        _tasks.DeleteFails = new ScheduleFailedException("boom");
        var reg = Registered();

        var code = new UninstallCleanup(_tasks, reg, new RollingLog(LogPath)).Run();

        Assert.Equal(0, code);
        Assert.False(KeysExist());
        Assert.Contains("boom", File.ReadAllText(LogPath));
    }

    [Fact]
    public void Run_NoLog_StillCleansUp()
    {
        _tasks.State = new TaskState(TaskPresence.Registered, "<x/>");
        var reg = Registered();

        Assert.Equal(UninstallCleanup.Ok, new UninstallCleanup(_tasks, reg, null).Run());

        Assert.Equal(TaskPresence.Absent, _tasks.State.Presence);
        Assert.False(KeysExist());
    }

    // R30: the Program Files uninstaller runs the cleanup as administrator; a foreign-code variable refuses it.
    [Theory]
    [InlineData("DOTNET_STARTUP_HOOKS", @"C:\x\hook.dll")]
    [InlineData("CORECLR_ENABLE_PROFILING", "1")]
    [InlineData("DOTNET_ADDITIONAL_DEPS", @"C:\x\deps.json")]
    public void Execute_ElevatedWithDangerousEnvironment_Refused(string name, string value)
    {
        var ran = false;

        var code = UninstallCleanup.Execute(true, n => n == name ? value : null, () => { ran = true; return 0; });

        Assert.Equal(UninstallCleanup.UnsafeEnvironment, code);
        Assert.NotEqual(UninstallCleanup.Ok, code);
        Assert.False(ran);
    }

    [Fact]
    public void Execute_ElevatedCleanEnvironment_Runs()
    {
        var ran = false;
        Assert.Equal(UninstallCleanup.Ok, UninstallCleanup.Execute(true, _ => null, () => { ran = true; return 0; }));
        Assert.True(ran);
    }

    // Not elevated (an old per-user uninstaller, a developer): the variables gain nothing, so the cleanup runs.
    [Fact]
    public void Execute_NotElevated_RunsEvenWithDangerousEnvironment()
    {
        var ran = false;
        UninstallCleanup.Execute(false, n => n == "DOTNET_STARTUP_HOOKS" ? "x" : null, () => { ran = true; return 0; });
        Assert.True(ran);
    }

    [Fact]
    public void WithDataDeletion_NotRequested_KeepsTheCleanupCode_DeletesNothing()
    {
        var called = false;
        Assert.Equal(UninstallCleanup.Ok, UninstallCleanup.WithDataDeletion(UninstallCleanup.Ok, false, () => called = true));
        Assert.False(called);
    }

    [Fact]
    public void WithDataDeletion_Deleted_KeepsTheCleanupCode() =>
        Assert.Equal(UninstallCleanup.Ok, UninstallCleanup.WithDataDeletion(UninstallCleanup.Ok, true, () => true));

    // Fix round 1: the uninstaller logs a distinct code when the data folder was not (fully) deleted.
    [Fact]
    public void WithDataDeletion_NotDeleted_DistinctCode()
    {
        var code = UninstallCleanup.WithDataDeletion(UninstallCleanup.Ok, true, () => false);

        Assert.Equal(UninstallCleanup.DataNotDeleted, code);
        Assert.NotEqual(UninstallCleanup.Ok, code);
        Assert.NotEqual(UninstallCleanup.UnsafeEnvironment, code);
    }

    [Fact]
    public void Run_UnregisterFails_StillDeletesTaskAndReturnsZero()
    {
        _tasks.State = new TaskState(TaskPresence.Registered, "<x/>");
        var reg = Registered();
        _reg.Key.Dispose(); // the classes root is closed: Unregister throws ObjectDisposedException

        var code = new UninstallCleanup(_tasks, reg, new RollingLog(LogPath)).Run();

        Assert.Equal(0, code);
        Assert.Equal(TaskPresence.Absent, _tasks.State.Presence);
        var log = File.ReadAllText(LogPath);
        Assert.Contains("Notification keys not removed", log);
        Assert.Contains("Cleanup finished with 1 failure(s)", log);
    }
}
