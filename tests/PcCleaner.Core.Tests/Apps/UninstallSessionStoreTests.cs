using Microsoft.Win32;
using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Tests.Apps;

public class UninstallSessionStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pccleaner-test-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Now = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private UninstallSessionStore Store() => new(_dir, () => Now);

    private static UninstallSnapshot Snap() => new(
        AppKind.Classic, "Foo", "Foo", "Foo Inc.", "1.0", InstallScope.Machine, @"C:\Apps\Foo", "\"C:\\x\\u.exe\"",
        new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Foo"), null, null,
        [@"C:\Apps\Foo\foo.exe"], [new ShortcutRef(@"C:\s\Foo.lnk", @"C:\Apps\Foo\foo.exe")],
        [new StartupValueRef(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Run", "Foo", "c", @"C:\Apps\Foo\foo.exe")],
        [new ServiceRef("FooSvc", "i", null)], [new TaskRef(@"\FooTask", @"C:\Apps\Foo\t.exe")], Now);

    private static UninstallSession Session(string id, DateTime created, SessionStep step = SessionStep.Removed, bool admin = false) =>
        new(id, Snap(), step, true, admin, @"C:\backup", created, created);

    // The elevated copy does not trust <data>\Kaldirma (spec §2.5 F3): sessions live for this run only, nothing touches the disk.
    [Fact]
    public void SessionStore_NoDirectory_KeepsSessionsInMemoryOnly()
    {
        var store = new UninstallSessionStore(null, () => Now);
        var id = UninstallSessionStore.NewId();
        var other = UninstallSessionStore.NewId();
        store.Save(Session(id, Now));
        store.Save(Session(other, Now.AddDays(-31)));

        Assert.Equal(id, store.Load(id)?.Id);
        Assert.Equal([id], store.LoadAll().Select(s => s.Id)); // older than 30 days: dropped, as on disk
        store.Delete(id);
        Assert.Null(store.Load(id));
        Assert.Empty(store.LoadAll());
        Assert.Throws<ArgumentException>(() => store.Save(Session("../x", Now)));
        Assert.False(Directory.Exists(_dir));
    }

    [Fact]
    public void SessionStore_RoundTrip()
    {
        var store = Store();
        var id = UninstallSessionStore.NewId();
        var s = Session(id, Now, SessionStep.NeedsAdmin, true);
        store.Save(s);

        var l = store.Load(id)!;

        Assert.Equal(s.Id, l.Id);
        Assert.Equal(s.Step, l.Step);
        Assert.Equal(s.RebootPending, l.RebootPending);
        Assert.Equal(s.AdminLeftoversRemain, l.AdminLeftoversRemain);
        Assert.Equal(s.BackupFolder, l.BackupFolder);
        Assert.Equal(s.CreatedUtc, l.CreatedUtc);
        Assert.Equal(s.UpdatedUtc, l.UpdatedUtc);
        Assert.Equal(s.Snapshot.Key, l.Snapshot.Key);
        Assert.Equal(s.Snapshot.DisplayName, l.Snapshot.DisplayName);
        Assert.Equal(s.Snapshot.Scope, l.Snapshot.Scope);
        Assert.Equal(s.Snapshot.ExePaths, l.Snapshot.ExePaths);
        Assert.Equal(s.Snapshot.Shortcuts, l.Snapshot.Shortcuts);
        Assert.Equal(s.Snapshot.StartupValues, l.Snapshot.StartupValues);
        Assert.Equal(s.Snapshot.Services, l.Snapshot.Services);
        Assert.Equal(s.Snapshot.Tasks, l.Snapshot.Tasks);
        Assert.Equal(s.Snapshot.TakenUtc, l.Snapshot.TakenUtc);
    }

    [Fact]
    public void SessionStore_RoundTripsSiblings_OldFilesHaveNone()
    {
        var store = Store();
        var id = UninstallSessionStore.NewId();
        var siblings = new[]
        {
            new SiblingInfo("Foo (EA)", AppKind.Classic, new UninstallKeyRef(RegistryHive.LocalMachine, RegistryView.Registry64,
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\{F}"), null),
            new SiblingInfo("Foo", AppKind.Store, null, "Foo_abc"),
        };
        store.Save(Session(id, Now) with { Snapshot = Snap() with { Siblings = siblings } });

        Assert.Equal(siblings, store.Load(id)!.Snapshot.Siblings);

        var old = UninstallSessionStore.NewId();
        store.Save(Session(old, Now));
        Assert.Null(store.Load(old)!.Snapshot.Siblings);
    }

    [Fact]
    public void SessionStore_RoundTripsGuessedFolder_OldFilesAreNotGuessed()
    {
        var store = Store();
        var id = UninstallSessionStore.NewId();
        store.Save(Session(id, Now) with { Snapshot = Snap() with { InstallFolderGuessed = true } });
        Assert.True(store.Load(id)!.Snapshot.InstallFolderGuessed);

        // A session saved before the field existed.
        var old = UninstallSessionStore.NewId();
        store.Save(Session(old, Now));
        var file = Path.Combine(_dir, old + ".json");
        var text = File.ReadAllText(file);
        Assert.Contains("installfolderguessed", text, StringComparison.OrdinalIgnoreCase);
        File.WriteAllText(file, System.Text.RegularExpressions.Regex.Replace(text, @",?\s*""InstallFolderGuessed""\s*:\s*false", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant));
        Assert.DoesNotContain("installfolderguessed", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
        Assert.False(store.Load(old)!.Snapshot.InstallFolderGuessed);
    }

    [Fact]
    public void SessionStore_WritesEnumsAsText()
    {
        var id = UninstallSessionStore.NewId();
        Store().Save(Session(id, Now));
        var text = File.ReadAllText(Path.Combine(_dir, id + ".json"));
        Assert.Contains("\"Removed\"", text);
        Assert.Contains("\"Machine\"", text);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void SessionStore_Save_Overwrites()
    {
        var store = Store();
        var id = UninstallSessionStore.NewId();
        store.Save(Session(id, Now));
        store.Save(Session(id, Now, SessionStep.Cleaned));
        Assert.Equal(SessionStep.Cleaned, store.Load(id)!.Step);
    }

    [Fact]
    public void SessionStore_RejectsBadId()
    {
        var store = Store();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(_dir)!, "x.json"), "{}");
        try
        {
            Assert.Null(store.Load(@"..\x"));
            Assert.Null(store.Load("ABC"));
            Assert.Null(store.Load(new string('A', 32)));
            Assert.Null(store.Load(""));
            Assert.Throws<ArgumentException>(() => store.Save(Session(@"..\x", Now)));
            store.Delete(@"..\x");
            Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(_dir)!, "x.json")));
        }
        finally { File.Delete(Path.Combine(Path.GetDirectoryName(_dir)!, "x.json")); }
    }

    [Fact]
    public void SessionStore_IdMismatch_ReturnsNull()
    {
        var store = Store();
        var a = UninstallSessionStore.NewId();
        var b = UninstallSessionStore.NewId();
        store.Save(Session(a, Now));
        File.Move(Path.Combine(_dir, a + ".json"), Path.Combine(_dir, b + ".json"));
        Assert.Null(store.Load(b));
    }

    [Fact]
    public void SessionStore_PrunesOld()
    {
        var store = Store();
        var old = UninstallSessionStore.NewId();
        var fresh = UninstallSessionStore.NewId();
        store.Save(Session(old, Now.AddDays(-31)));
        store.Save(Session(fresh, Now.AddDays(-29)));

        var all = store.LoadAll();

        Assert.Equal([fresh], all.Select(s => s.Id));
        Assert.False(File.Exists(Path.Combine(_dir, old + ".json")));
        Assert.True(File.Exists(Path.Combine(_dir, fresh + ".json")));
    }

    [Fact]
    public void SessionStore_CorruptFile_SkippedAndDeleted()
    {
        var store = Store();
        var good = UninstallSessionStore.NewId();
        store.Save(Session(good, Now));
        var bad = UninstallSessionStore.NewId();
        File.WriteAllText(Path.Combine(_dir, bad + ".json"), "{ not json");

        var all = store.LoadAll();

        Assert.Equal([good], all.Select(s => s.Id));
        Assert.False(File.Exists(Path.Combine(_dir, bad + ".json")));
    }

    [Fact]
    public void SessionStore_LoadAll_KeepsAFileItCannotReadRightNow()
    {
        var store = Store();
        var id = UninstallSessionStore.NewId();
        store.Save(Session(id, Now));
        var file = Path.Combine(_dir, id + ".json");

        // Another program (a virus scanner, a backup) holds the file: reading fails, deleting would succeed.
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Delete))
            Assert.Empty(store.LoadAll());

        Assert.Equal([id], store.LoadAll().Select(s => s.Id));
    }

    [Fact]
    public void SessionStore_IdWithTrailingNewline_Rejected()
    {
        var id = UninstallSessionStore.NewId();
        Store().Save(Session(id, Now));
        Assert.Null(Store().Load(id + "\n"));
        Assert.Throws<ArgumentException>(() => Store().Save(Session(id + "\n", Now)));
    }

    [Fact]
    public void SessionStore_FutureDated_TreatedAsCorrupt()
    {
        var store = Store();
        var future = UninstallSessionStore.NewId();
        var soon = UninstallSessionStore.NewId();
        store.Save(Session(future, Now.AddDays(2)));
        store.Save(Session(soon, Now.AddHours(12)));

        Assert.Equal([soon], store.LoadAll().Select(s => s.Id));
        Assert.False(File.Exists(Path.Combine(_dir, future + ".json")));
    }

    [Fact]
    public void SessionStore_OversizedFile_NullAndDeleted()
    {
        var store = Store();
        var id = UninstallSessionStore.NewId();
        store.Save(Session(id, Now));
        var file = Path.Combine(_dir, id + ".json");
        File.AppendAllText(file, new string(' ', 1024 * 1024 + 1));

        Assert.Null(store.Load(id));
        Assert.False(File.Exists(file));
    }

    [Theory]
    [InlineData("\"exePaths\": [", "\"exePaths\": null, \"x\": [")]
    [InlineData("\"shortcuts\": [", "\"shortcuts\": null, \"x\": [")]
    [InlineData("\"startupValues\": [", "\"startupValues\": null, \"x\": [")]
    [InlineData("\"services\": [", "\"services\": null, \"x\": [")]
    [InlineData("\"tasks\": [", "\"tasks\": null, \"x\": [")]
    [InlineData("\"step\": \"Removed\"", "\"step\": 99")]
    [InlineData("\"kind\": \"Classic\"", "\"kind\": 7")]
    [InlineData("\"scope\": \"Machine\"", "\"scope\": 5")]
    [InlineData("\"displayName\": \"Foo\"", "\"displayName\": \"\"")]
    [InlineData("\"displayName\": \"Foo\"", "\"displayName\": null")]
    [InlineData("\"productName\": \"Foo\"", "\"productName\": null")]
    [InlineData("\"productName\": \"Foo\"", "\"productName\": \" \"")]
    public void SessionStore_UntrustworthyContent_NullAndDeleted(string find, string replace)
    {
        var store = Store();
        var id = UninstallSessionStore.NewId();
        store.Save(Session(id, Now));
        var file = Path.Combine(_dir, id + ".json");
        var text = File.ReadAllText(file);
        Assert.Contains(find, text);
        File.WriteAllText(file, text.Replace(find, replace));

        Assert.Null(store.Load(id));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void SessionStore_LoadAll_MissingDirectory_IsEmpty() => Assert.Empty(Store().LoadAll());

    [Fact]
    public void SessionStore_Delete_RemovesFile()
    {
        var store = Store();
        var id = UninstallSessionStore.NewId();
        store.Save(Session(id, Now));
        store.Delete(id);
        Assert.Null(store.Load(id));
    }

    [Fact]
    public void NewId_Is32Hex() => Assert.Matches("^[0-9a-f]{32}$", UninstallSessionStore.NewId());

    [Theory]
    [InlineData(SessionStep.Removed, false, true)]
    [InlineData(SessionStep.Removed, true, true)]
    [InlineData(SessionStep.Cleaned, true, true)]
    [InlineData(SessionStep.Cleaned, false, false)]
    [InlineData(SessionStep.StillInstalled, false, false)]
    [InlineData(SessionStep.StillInstalled, true, false)]
    public void IsPending_Rules(SessionStep step, bool admin, bool expected) =>
        Assert.Equal(expected, Session("a", Now, step, admin).IsPending);
}
