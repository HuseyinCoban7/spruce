using Microsoft.Data.Sqlite;
using PcCleaner.Core.History;
using PcCleaner.Core.Notifications;
using PcCleaner.Core.Scheduling;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Scheduling;

public class ScheduleServiceTests : IDisposable
{
    private const string Exe = @"C:\Apps\PcCleaner.exe";
    private const string Sid = "S-1-5-21-1-2-3-1001";
    private static readonly DateTime Now = new(2026, 11, 27, 9, 0, 0);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-" + Guid.NewGuid());
    private readonly TestRegistryKey _reg = new();
    private readonly FakeTaskScheduler _tasks = new();
    private readonly FakeNotifier _notifier = new();
    private readonly SettingsStore _settings;
    private bool _other;

    public ScheduleServiceTests()
    {
        Directory.CreateDirectory(_dir);
        _settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _reg.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private NotificationRegistration Registration(string exe = Exe) => new(_reg.Key, exe, @"C:\Apps\icon.ico");

    private ScheduleService Make(NotificationRegistration? registration = null, string exe = Exe) =>
        new(_tasks, registration ?? Registration(), _notifier, _settings, null, () => _other, exe, Sid, () => Now);

    private static TaskState Registered(ScheduleFrequency f, string exe = Exe) =>
        new(TaskPresence.Registered, TaskXml.Build(f, exe, Sid, Now));

    [Fact]
    public void Get_Absent_OfferVisible()
    {
        var s = Make().Get();
        Assert.Equal(TaskPresence.Absent, s.State);
        Assert.True(s.OfferVisible);
        Assert.Null(s.Frequency);
    }

    [Fact]
    public void Get_Absent_Dismissed_NoOffer()
    {
        _settings.Update(x => x with { ScheduleOfferDismissed = true });
        Assert.False(Make().Get().OfferVisible);
    }

    [Fact]
    public void Get_OtherAccount_NoOfferAndFlag()
    {
        _other = true;
        var s = Make().Get();
        Assert.False(s.OfferVisible);
        Assert.True(s.OtherAccount);
    }

    [Fact]
    public void Get_Unknown_NoOffer()
    {
        _tasks.State = new TaskState(TaskPresence.Unknown, null);
        var s = Make().Get();
        Assert.Equal(TaskPresence.Unknown, s.State);
        Assert.False(s.OfferVisible);
    }

    [Fact]
    public void Get_RegisteredUnparseable_Unknown()
    {
        _tasks.State = new TaskState(TaskPresence.Registered, "garbage");
        var s = Make().Get();
        Assert.Equal(TaskPresence.Unknown, s.State);
        Assert.False(s.OfferVisible);
        Assert.Null(s.Frequency);
    }

    [Fact]
    public void Get_Registered_FrequencyAndPathMismatch()
    {
        _tasks.State = Registered(ScheduleFrequency.Weekly, @"C:\Old\PcCleaner.exe");
        var s = Make().Get();
        Assert.Equal(TaskPresence.Registered, s.State);
        Assert.Equal(ScheduleFrequency.Weekly, s.Frequency);
        Assert.True(s.PathMismatch);

        _tasks.State = Registered(ScheduleFrequency.Weekly, Exe.ToUpperInvariant());
        Assert.False(Make().Get().PathMismatch);
    }

    [Fact]
    public void Set_Weekly_RegistersTaskThenNotificationKeys()
    {
        var reg = Registration();
        Make(reg).Set(ScheduleFrequency.Weekly);

        Assert.Equal(["Register"], _tasks.Calls);
        Assert.Equal(ScheduleFrequency.Weekly, TaskXml.Parse(_tasks.State.Xml!)!.Value.Frequency);
        Assert.True(reg.IsCurrent());
    }

    [Fact]
    public void Set_Off_DeletesTaskAndKeys()
    {
        var reg = Registration();
        reg.Register();
        Make(reg).Set(ScheduleFrequency.Off);

        Assert.Equal(["Delete"], _tasks.Calls);
        Assert.False(reg.IsCurrent());
    }

    [Fact]
    public void Set_TaskFails_KeysUnchanged_Throws()
    {
        var reg = Registration();
        var before = reg.IsCurrent();
        _tasks.RegisterFails = new ScheduleFailedException("boom");

        Assert.Throws<ScheduleFailedException>(() => Make(reg).Set(ScheduleFrequency.Daily));
        Assert.Equal(before, reg.IsCurrent());
    }

    [Fact]
    public void Set_OtherAccount_Throws_NothingCalled()
    {
        _other = true;
        var reg = Registration();

        Assert.Throws<OtherAccountException>(() => Make(reg).Set(ScheduleFrequency.Daily));
        Assert.Empty(_tasks.Calls);
        Assert.False(reg.IsCurrent());
    }

    [Fact]
    public void Reconcile_SameExe_StaleKeys_Rewrites()
    {
        Registration(@"C:\Old\PcCleaner.exe").Register();
        _tasks.State = Registered(ScheduleFrequency.Daily);
        var reg = Registration();
        Assert.False(reg.IsCurrent());

        Make(reg).Reconcile();

        Assert.True(reg.IsCurrent());
    }

    // Task 8 migration: the old per-user uninstaller deleted the task (its keys may be left pointing at the old exe). The
    // Program Files copy then removes the keys and reports the schedule as absent (the Settings card shows it as off).
    [Fact]
    public void AfterMigration_TaskGone_ReconcileRemovesOldKeys_GetReportsAbsent()
    {
        const string oldExe = @"C:\Users\u\AppData\Local\Programs\PC Cleaner\PcCleaner.App.exe";
        const string newExe = @"C:\Program Files\PC Cleaner\PcCleaner.App.exe";
        _settings.Update(x => x with { ScheduleOfferDismissed = true });
        Registration(oldExe).Register();
        _tasks.State = Registered(ScheduleFrequency.Weekly, oldExe);
        _tasks.Delete(); // the old uninstaller's --uninstall-cleanup

        var service = Make(Registration(newExe), newExe);
        service.Reconcile();
        var status = service.Get();

        Assert.Null(_reg.Key.OpenSubKey(NotificationRegistration.Scheme));
        Assert.Null(_reg.Key.OpenSubKey(@"AppUserModelId\" + NotificationRegistration.Aumid));
        Assert.Equal(TaskPresence.Absent, status.State);
        Assert.Null(status.Frequency);
        Assert.False(status.PathMismatch);
        Assert.False(status.OfferVisible);
    }

    [Fact]
    public void Reconcile_TaskAbsent_RemovesKeys()
    {
        var reg = Registration();
        reg.Register();

        Make(reg).Reconcile();

        Assert.False(reg.IsCurrent());
        Assert.Null(_reg.Key.OpenSubKey(NotificationRegistration.Scheme));
        Assert.Null(_reg.Key.OpenSubKey(@"AppUserModelId\" + NotificationRegistration.Aumid));
    }

    [Fact]
    public void Reconcile_OtherAccount_Untouched()
    {
        _other = true;
        var reg = Registration();
        reg.Register();

        Make(reg).Reconcile();

        Assert.True(reg.IsCurrent());
        Assert.DoesNotContain("Register", _tasks.Calls);
        Assert.DoesNotContain("Delete", _tasks.Calls);
    }

    [Fact]
    public void Reconcile_TaskRunsOtherExe_Untouched()
    {
        var old = Registration(@"C:\Old\PcCleaner.exe");
        old.Register();
        _tasks.State = Registered(ScheduleFrequency.Weekly, @"C:\Old\PcCleaner.exe");

        Make().Reconcile();

        Assert.True(old.IsCurrent());
        Assert.False(Registration().IsCurrent());
    }

    [Fact]
    public void Reconcile_SameExeDifferentCase_StaleKeys_Rewrites()
    {
        _tasks.State = Registered(ScheduleFrequency.Monthly, Exe.ToUpperInvariant());
        var reg = Registration();

        Make(reg).Reconcile();

        Assert.True(reg.IsCurrent());
    }

    [Fact]
    public void Reconcile_Unknown_Untouched()
    {
        var reg = Registration();
        reg.Register();
        _tasks.State = new TaskState(TaskPresence.Unknown, null);

        Make(reg).Reconcile();

        Assert.True(reg.IsCurrent());
    }

    [Fact]
    public void Reconcile_QueryThrows_DoesNotThrow()
    {
        var reg = Registration();
        reg.Register();
        _tasks.QueryFails = new InvalidOperationException("boom");

        Make(reg).Reconcile();

        Assert.True(reg.IsCurrent());
    }

    [Fact]
    public void Set_StoresOfferDismissed()
    {
        var service = Make();
        service.Set(ScheduleFrequency.Weekly);
        service.Set(ScheduleFrequency.Off);

        Assert.False(service.Get().OfferVisible);
        Assert.True(_settings.Load().ScheduleOfferDismissed);
    }

    [Fact]
    public void Set_Fails_OfferNotDismissed()
    {
        _tasks.RegisterFails = new ScheduleFailedException("boom");

        Assert.Throws<ScheduleFailedException>(() => Make().Set(ScheduleFrequency.Daily));
        Assert.False(_settings.Load().ScheduleOfferDismissed);
    }

    [Fact]
    public void Get_HistoryThrows_LastRunNull()
    {
        var db = Path.Combine(_dir, "future.db");
        using (var c = new SqliteConnection($"Data Source={db};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version=99";
            cmd.ExecuteNonQuery();
        }
        var history = new HistoryService(new HistoryStore(db), () => Now.ToUniversalTime());
        _tasks.State = Registered(ScheduleFrequency.Weekly);

        var s = new ScheduleService(_tasks, Registration(), _notifier, _settings, history, () => _other, Exe, Sid, () => Now).Get();

        Assert.Equal(TaskPresence.Registered, s.State);
        Assert.Equal(ScheduleFrequency.Weekly, s.Frequency);
        Assert.Null(s.LastRunUtc);
    }

    [Fact]
    public void SendTest_RegistersAndShows()
    {
        var reg = Registration();
        var shown = Make(reg).SendTest();

        Assert.True(shown);
        Assert.True(reg.IsCurrent());
        var m = Assert.Single(_notifier.Shown);
        Assert.Equal(NotificationText.TestTitle, m.Title);
        Assert.Equal(NotificationText.TestBody, m.Body);
        Assert.Equal("gecmis", m.Screen);
    }
}
