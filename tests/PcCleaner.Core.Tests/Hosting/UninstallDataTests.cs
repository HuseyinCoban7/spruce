using System.Security.Principal;
using PcCleaner.Core.Hosting;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Hosting;

/// <summary>
/// R29/R30: the uninstaller's data deletion runs elevated inside a user-writable folder, so it deletes through pinned,
/// no-follow handles, keeps Yedekler, and leaves a data folder alone that is a link or belongs to another account.
/// </summary>
public class UninstallDataTests : IDisposable
{
    private static readonly string Me = WindowsIdentity.GetCurrent().User!.Value;
    private const string OtherSid = "S-1-5-21-1-2-3-1001";

    private readonly TempTree _t = new();

    public void Dispose() => _t.Dispose();

    private string Data => Path.Combine(_t.Root, "PCCleaner");

    private string DataWithContent()
    {
        _t.File(@"PCCleaner\settings.json", 10);
        _t.File(@"PCCleaner\gecmis.db", 100);
        _t.File(@"PCCleaner\Kayitlar\kaldirma.log", 5);
        _t.File(@"PCCleaner\WebView2\Default\Cache\data_0", 5);
        var ro = _t.File(@"PCCleaner\IkonOnbellegi\x.png", 5);
        File.SetAttributes(ro, FileAttributes.ReadOnly);
        return Data;
    }

    [Fact]
    public void DeleteExceptBackups_KeepsYedekler_DeletesEverythingElse()
    {
        var data = DataWithContent();
        var backup = _t.File(@"PCCleaner\Yedekler\20261204-x\kayit.reg", 10);

        Assert.True(UninstallData.DeleteExceptBackups(data, Me));

        Assert.True(File.Exists(backup));
        Assert.Equal([Path.Combine(data, "Yedekler")], Directory.EnumerateFileSystemEntries(data));
    }

    [Fact]
    public void DeleteExceptBackups_NoBackups_DataFolderRemoved()
    {
        var data = DataWithContent();

        Assert.True(UninstallData.DeleteExceptBackups(data, Me));

        Assert.False(Directory.Exists(data));
    }

    [Fact]
    public void DeleteExceptBackups_JunctionsInside_RemovedAsLinks_TargetSurvives()
    {
        var data = DataWithContent();
        var outside = _t.File(@"outside\keep.txt", 10);
        _t.Junction(@"PCCleaner\link", "outside");
        _t.Junction(@"PCCleaner\Kayitlar\deeper", "outside");

        Assert.True(UninstallData.DeleteExceptBackups(data, Me));

        Assert.False(Directory.Exists(data));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void DeleteExceptBackups_YedeklerIsAJunction_LeftAlone_TargetSurvives()
    {
        var data = DataWithContent();
        var outside = _t.File(@"outside\keep.txt", 10);
        _t.Junction(@"PCCleaner\Yedekler", "outside");

        Assert.True(UninstallData.DeleteExceptBackups(data, Me));

        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(Path.Combine(data, "Yedekler", "keep.txt")));
    }

    [Fact]
    public void DeleteExceptBackups_DataFolderIsAJunction_NothingDeleted()
    {
        var target = _t.File(@"elsewhere\settings.json", 10);
        _t.Junction("PCCleaner", "elsewhere");

        Assert.False(UninstallData.DeleteExceptBackups(Data, Me));

        Assert.True(File.Exists(target));
    }

    [Fact]
    public void DeleteExceptBackups_ReachedThroughALinkedParent_NothingDeleted()
    {
        var real = _t.File(@"real\PCCleaner\settings.json", 10);
        _t.Junction("via", "real");

        Assert.False(UninstallData.DeleteExceptBackups(Path.Combine(_t.Root, "via", "PCCleaner"), Me));

        Assert.True(File.Exists(real));
    }

    // Elevated, the test's folders are owned by Administrators, which is trusted too.
    [UnelevatedFact]
    public void DeleteExceptBackups_OwnedByAnotherAccount_NothingDeleted()
    {
        var data = DataWithContent();

        Assert.False(UninstallData.DeleteExceptBackups(data, OtherSid));

        Assert.True(File.Exists(Path.Combine(data, "settings.json")));
    }

    [Fact]
    public void DeleteExceptBackups_NoDataFolder_True() =>
        Assert.True(UninstallData.DeleteExceptBackups(Data, Me));
}
