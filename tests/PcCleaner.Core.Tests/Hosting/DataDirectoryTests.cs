using PcCleaner.Core.Hosting;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Hosting;

public class DataDirectoryTests
{
    private const string Local = @"C:\Users\u\AppData\Local";
    private static readonly string Default = Path.Combine(Local, "PCCleaner");

    private static string? Resolve(string? env) => DataDirectory.Resolve(_ => env, Local);

    [Fact]
    public void NoEnv_UsesDefault() => Assert.Equal(Default, Resolve(null));

    [Fact]
    public void EmptyEnv_UsesDefault() => Assert.Equal(Default, Resolve(""));

    [Fact]
    public void FullyQualifiedDriveLetterPath_IsUsed() => Assert.Equal(@"C:\tmp\x", Resolve(@"C:\tmp\x"));

    /// <summary>Set but unusable must fail closed: never quietly fall back to the real data folder.</summary>
    [Theory]
    [InlineData("relative")]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\?\C:\x")]
    [InlineData(@"\\?\UNC\s\x")]
    [InlineData("C:/tmp/x")]
    [InlineData("C:")]
    [InlineData("C:tmp")]
    [InlineData(" ")]
    public void SetButInvalid_IsNull(string env) => Assert.Null(Resolve(env));

    [Fact]
    public void ReadsTheDocumentedVariable()
    {
        string? asked = null;
        DataDirectory.Resolve(n => { asked = n; return null; }, Local);
        Assert.Equal("PCCLEANER_DATA_DIR", asked);
    }
}

/// <summary>The elevated copy's data-folder checks (spec §2.5 F3).</summary>
public class DataDirectoryTrustTests
{
    private const string Me = "S-1-5-21-1-2-3-1001";
    private const string Data = @"C:\Users\u\AppData\Local\PCCleaner";

    [Theory]
    [InlineData(Me)]
    [InlineData("S-1-5-32-544")] // Administrators: what the elevated copy itself creates
    public void IsTrusted_OwnedByUserOrAdministrators_NoLink(string owner) =>
        Assert.True(DataDirectory.IsTrusted(Data, _ => false, _ => owner, Me));

    [Fact]
    public void IsTrusted_Link_Untrusted() => Assert.False(DataDirectory.IsTrusted(Data, _ => true, _ => Me, Me));

    [Theory]
    [InlineData("S-1-5-21-1-2-3-1002")] // another account
    [InlineData("S-1-1-0")]             // Everyone
    [InlineData(null)]                  // owner unreadable
    public void IsTrusted_OtherOrUnknownOwner_Untrusted(string? owner) =>
        Assert.False(DataDirectory.IsTrusted(Data, _ => false, _ => owner, Me));

    [Fact]
    public void IsTrusted_ProbeThrows_Untrusted()
    {
        Assert.False(DataDirectory.IsTrusted(Data, _ => throw new IOException("gone"), _ => Me, Me));
        Assert.False(DataDirectory.IsTrusted(Data, _ => false, _ => throw new UnauthorizedAccessException(), Me));
    }

    [Fact]
    public void Check_UntrustedRoot_SubfoldersNeitherCreatedNorChecked()
    {
        var touched = new List<string>();
        var trust = DataDirectory.Check(Data, [DataDirectory.Sessions], p => { touched.Add(p); return p == Data; }, _ => Me, Me, touched.Add);
        Assert.False(trust.RootTrusted);
        Assert.False(trust.Trusts(DataDirectory.Sessions));
        Assert.Equal([Data], touched);
    }

    [Fact]
    public void Check_LinkedSubfolder_OnlyThatOneUntrusted()
    {
        var created = new List<string>();
        var backups = Path.Combine(Data, DataDirectory.Backups);
        var trust = DataDirectory.Check(Data, [DataDirectory.Icons, DataDirectory.Backups, DataDirectory.Sessions],
            p => p == backups, _ => Me, Me, created.Add);
        Assert.True(trust.RootTrusted);
        Assert.True(trust.Trusts(DataDirectory.Icons));
        Assert.False(trust.Trusts(DataDirectory.Backups));
        Assert.True(trust.Trusts(DataDirectory.Sessions));
        Assert.Equal([DataDirectory.Backups], trust.Untrusted);
        Assert.Equal([Path.Combine(Data, DataDirectory.Icons), backups, Path.Combine(Data, DataDirectory.Sessions)], created);
    }

    [Fact]
    public void Check_CreateFails_Untrusted()
    {
        var trust = DataDirectory.Check(Data, [DataDirectory.Icons], _ => false, _ => Me, Me, _ => throw new IOException("denied"));
        Assert.True(trust.RootTrusted);
        Assert.False(trust.Trusts(DataDirectory.Icons));
    }

    // R18: a trusted subfolder is also sealed (kept non-empty); one that cannot be sealed is not used.
    [Fact]
    public void Check_SealsTrustedSubfolders_UnsealableUntrusted()
    {
        var sealedDirs = new List<string>();
        var sessions = Path.Combine(Data, DataDirectory.Sessions);
        var backups = Path.Combine(Data, DataDirectory.Backups);
        var trust = DataDirectory.Check(Data, [DataDirectory.Icons, DataDirectory.Backups, DataDirectory.Sessions],
            p => p == backups, _ => Me, Me, _ => { }, p => { sealedDirs.Add(p); return p != sessions; });
        Assert.Equal([DataDirectory.Backups, DataDirectory.Sessions], trust.Untrusted);
        Assert.Equal([Path.Combine(Data, DataDirectory.Icons), sessions], sealedDirs); // a linked folder is never sealed
    }

    [Fact]
    public void Trusted_EverythingTrusted() => Assert.True(DataFolderTrust.All.Trusts(DataDirectory.Icons));
}

/// <summary>The Windows probe on scratch temp folders (junctions via mklink /J, no admin needed).</summary>
public class DataFolderPinsTests : IDisposable
{
    private readonly TempTree _t = new();
    private static readonly string Me = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;

    public void Dispose() => _t.Dispose();

    [Fact]
    public void DataDirectory_ReparseSubfolder_Untrusted()
    {
        var data = Path.Combine(_t.Root, "PCCleaner");
        Directory.CreateDirectory(Path.Combine(data, DataDirectory.Icons));
        Directory.CreateDirectory(Path.Combine(_t.Root, "privileged"));
        _t.Junction(@"PCCleaner\" + DataDirectory.Sessions, "privileged");

        using var pins = new DataFolderPins();
        var trust = DataDirectory.Check(data, [DataDirectory.Icons, DataDirectory.Sessions, DataDirectory.Backups],
            pins.IsReparse, pins.OwnerSid, Me, p => Directory.CreateDirectory(p));

        Assert.True(trust.RootTrusted);
        Assert.Equal([DataDirectory.Sessions], trust.Untrusted);
        Assert.True(Directory.Exists(Path.Combine(data, DataDirectory.Backups)));
    }

    [Fact]
    public void DataDirectory_RootIsJunction_Untrusted()
    {
        Directory.CreateDirectory(Path.Combine(_t.Root, "privileged"));
        var data = _t.Junction("PCCleaner", "privileged");
        using var pins = new DataFolderPins();
        Assert.False(DataDirectory.Check(data, [DataDirectory.Icons], pins.IsReparse, pins.OwnerSid, Me, p => Directory.CreateDirectory(p)).RootTrusted);
        Assert.False(Directory.Exists(Path.Combine(_t.Root, "privileged", DataDirectory.Icons)));
    }

    [Fact]
    public void OwnerSid_OfOwnFolder_IsTheCurrentUserOrAdministrators()
    {
        var dir = Path.Combine(_t.Root, "own");
        Directory.CreateDirectory(dir);
        using var pins = new DataFolderPins();
        Assert.Contains(pins.OwnerSid(dir), new[] { Me, DataDirectory.AdministratorsSid });
        Assert.Null(pins.OwnerSid(Path.Combine(_t.Root, "missing")));
        Assert.True(pins.IsReparse(Path.Combine(_t.Root, "missing"))); // cannot be opened: treated as not what it seems
    }

    [Fact]
    public void Seal_CheckedFolderCannotBecomeJunction_UntilDisposed()
    {
        var dir = Path.Combine(_t.Root, "Kaldirma");
        var target = Path.Combine(_t.Root, "privileged");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(target);
        using (var pins = new DataFolderPins())
        {
            Assert.False(pins.IsReparse(dir));
            Assert.True(pins.Seal(dir));
            Assert.Throws<System.ComponentModel.Win32Exception>(() => MountPoint.Set(dir, target));
        }
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir));
    }

    [Fact]
    public void Seal_CannotPlant_False()
    {
        var dir = Path.Combine(_t.Root, "Kaldirma");
        Directory.CreateDirectory(dir);
        _t.DenyCreate("Kaldirma");
        using var pins = new DataFolderPins();
        Assert.False(pins.Seal(dir));
    }

    // Once checked, a trusted folder stays put for the session: it cannot be renamed away and replaced by a link.
    [Fact]
    public void CheckedFolder_IsPinnedUntilDisposed()
    {
        var dir = Path.Combine(_t.Root, "PCCleaner");
        Directory.CreateDirectory(dir);
        using (var pins = new DataFolderPins())
        {
            Assert.False(pins.IsReparse(dir));
            Assert.ThrowsAny<IOException>(() => Directory.Move(dir, dir + "-moved"));
        }
        Directory.Move(dir, dir + "-moved");
    }

    // ---------------- R35: fixed-name files the elevated copy opens by name ----------------

    [Fact]
    public void CheckFiles_NothingLinked_None()
    {
        var asked = new List<string>();
        var links = DataDirectory.CheckFiles(@"C:\d", @"Kayitlar\sessiz-tarama.log", p => { asked.Add(p); return false; });

        Assert.Equal(DataFileLinks.None, links);
        Assert.Equal(
        [
            @"C:\d\gecmis.db", @"C:\d\gecmis.db-wal", @"C:\d\gecmis.db-shm", @"C:\d\settings.json", @"C:\d\paket-boyutlari.json",
            @"C:\d\Kayitlar\sessiz-tarama.log",
        ], asked);
    }

    [Theory]
    [InlineData("gecmis.db", true, false, false, false)]
    [InlineData("gecmis.db-wal", true, false, false, false)]
    [InlineData("gecmis.db-shm", true, false, false, false)]
    [InlineData("settings.json", false, true, false, false)]
    [InlineData("paket-boyutlari.json", false, false, true, false)]
    [InlineData(@"Kayitlar\kaldirma.log", false, false, false, true)]
    public void CheckFiles_EachLinkedFileTurnsOffItsFeature(string linked, bool history, bool settings, bool sizes, bool log) =>
        Assert.Equal(new DataFileLinks(history, settings, sizes, log),
            DataDirectory.CheckFiles(@"C:\d", @"Kayitlar\kaldirma.log", p => p.Equals(Path.Combine(@"C:\d", linked), StringComparison.OrdinalIgnoreCase)));

    [Fact]
    public void CheckFiles_ProbeThrows_CountsAsLinked() =>
        Assert.Equal(new DataFileLinks(true, true, true, true),
            DataDirectory.CheckFiles(@"C:\d", "x.log", _ => throw new UnauthorizedAccessException()));

    [Fact]
    public void CheckFiles_NoLogFile_LogNeverChecked()
    {
        var links = DataDirectory.CheckFiles(@"C:\d", null, p => p.EndsWith(".log", StringComparison.OrdinalIgnoreCase));
        Assert.False(links.Log);
    }

    [Fact]
    public void IsLinkedFile_PlainOrMissingFile_False()
    {
        var file = _t.File("settings.json", 10);
        Assert.False(DataDirectory.IsLinkedFile(file));
        Assert.False(DataDirectory.IsLinkedFile(Path.Combine(_t.Root, "gecmis.db")));
        Assert.False(DataDirectory.IsLinkedFile(Path.Combine(_t.Root, "missing", "gecmis.db")));
    }

    [Fact]
    public void IsLinkedFile_FolderOrJunction_True()
    {
        Directory.CreateDirectory(Path.Combine(_t.Root, "privileged"));
        Directory.CreateDirectory(Path.Combine(_t.Root, "gecmis.db"));
        Assert.True(DataDirectory.IsLinkedFile(Path.Combine(_t.Root, "gecmis.db")));
        Assert.True(DataDirectory.IsLinkedFile(_t.Junction("settings.json", "privileged")));
    }

    [Fact]
    public void IsLinkedFile_HardLink_True()
    {
        var target = _t.File(@"privileged\target.txt", 10);
        var link = Path.Combine(_t.Root, "paket-boyutlari.json");
        Assert.True(CreateHardLinkW(link, target, IntPtr.Zero), "hard link not created");
        Assert.True(DataDirectory.IsLinkedFile(link));
        Assert.True(DataDirectory.IsLinkedFile(target));
    }

    [Fact]
    public void IsLinkedFile_FileSymlink_TrueAndTargetUntouched()
    {
        var target = _t.File(@"privileged\target.txt", 10);
        var link = Path.Combine(_t.Root, "gecmis.db-wal");
        try { File.CreateSymbolicLink(link, target); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // No Developer Mode and not elevated: a file symlink cannot be made here. Covered by the fakes above.
            return;
        }
        Assert.True(DataDirectory.IsLinkedFile(link));
        Assert.Equal(DataFileLinks.None with { History = true }, DataDirectory.CheckFiles(_t.Root, null, DataDirectory.IsLinkedFile));
        Assert.Equal(10, new FileInfo(target).Length);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string fileName, string existingFileName, IntPtr securityAttributes);
}
