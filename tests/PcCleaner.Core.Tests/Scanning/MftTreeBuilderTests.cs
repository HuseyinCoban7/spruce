using PcCleaner.Core.Scanning;
using PcCleaner.Core.Scanning.Mft;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Scanning;

public class MftTreeBuilderTests
{
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;
    private const long MB = 1_048_576;

    private static MftRecord File(ulong n, ulong parent, string name, long size, FileAttributes a = 0, bool inUse = true, ulong baseRec = 0)
        => new(n, parent, name, false, size, inUse, baseRec, a);

    private static MftRecord Dir(ulong n, ulong parent, string name, FileAttributes a = 0, bool inUse = true)
        => new(n, parent, name, true, 0, inUse, 0, a);

    private static readonly MftRecord RootRec = Dir(5, 5, ".");

    private static DirNode Build(string rootPath, params MftRecord[] records)
        => MftTreeBuilder.Build(records, @"C:\", rootPath);

    [Fact] public void Build_LinksChildrenFromRoot_AndAggregatesSizesBottomUp()
    {
        var root = Build(@"C:\", RootRec,
            Dir(20, 5, "Users"), Dir(21, 20, "u"), File(40, 21, "a.bin", 300),
            File(41, 5, "big.iso", 2 * MB), File(42, 5, "s.txt", 100));

        Assert.Equal(@"C:\", root.Name); Assert.Equal(@"C:\", root.FullPath); Assert.Null(root.Parent);
        Assert.Equal(2 * MB + 400, root.SizeBytes); Assert.Equal(3, root.FileCount);
        var users = Assert.Single(root.Children);
        Assert.Equal("Users", users.Name); Assert.Equal(@"C:\Users", users.FullPath); Assert.Same(root, users.Parent);
        Assert.Equal(300, users.SizeBytes); Assert.Equal(1, users.FileCount);
        var u = Assert.Single(users.Children);
        Assert.Equal(@"C:\Users\u", u.FullPath); Assert.Same(users, u.Parent);
        Assert.Equal(300, u.SmallFilesBytes); Assert.Equal(1, u.SmallFilesCount);
        var big = Assert.Single(root.LargeFiles);
        Assert.Equal(new FileEntry("big.iso", @"C:\big.iso", 2 * MB), big);
        Assert.Equal(100, root.SmallFilesBytes); Assert.Equal(1, root.SmallFilesCount);
    }

    [Fact] public void Build_UsesLargeFileThresholdInclusive()
    {
        var root = Build(@"C:\", RootRec, File(30, 5, "exact.bin", MB), File(31, 5, "under.bin", MB - 1));
        Assert.Equal("exact.bin", Assert.Single(root.LargeFiles).Name);
        Assert.Equal(MB - 1, root.SmallFilesBytes);
    }

    [Fact] public void Build_ExcludesNtfsMetafilesAndExtend_ButKeepsDollarNamedUserFolders()
    {
        var root = Build(@"C:\", RootRec,
            File(0, 5, "$MFT", 500 * MB), File(2, 5, "$LogFile", 64 * MB), File(6, 5, "$Bitmap", 3 * MB),
            Dir(11, 5, "$Extend"), File(30, 11, "$UsnJrnl", 32 * MB), Dir(31, 11, "$RmMetadata"),
            Dir(36, 5, "$Recycle.Bin"), File(37, 36, "$R123.txt", 10));

        Assert.Equal("$Recycle.Bin", Assert.Single(root.Children).Name);
        Assert.Equal(10, root.SizeBytes); Assert.Equal(1, root.FileCount); Assert.Empty(root.LargeFiles);
    }

    [Fact] public void Build_CountsHardLinkedFileOnce_UnderItsFirstName()
    {
        var raw = new MftRecordBuilder().InUse().Number(50).FileName(20, "a.dll").FileName(21, "b.dll").Data(false, 2 * MB).Build();
        var rec = MftRecordParser.Parse(raw, 512)!;
        var root = Build(@"C:\", RootRec, Dir(20, 5, "WinSxS"), Dir(21, 5, "System32"), rec);

        Assert.Equal(2 * MB, root.SizeBytes); Assert.Equal(1, root.FileCount);
        Assert.Single(root.Children.Single(c => c.Name == "WinSxS").LargeFiles);
        Assert.Empty(root.Children.Single(c => c.Name == "System32").LargeFiles);
    }

    [Fact] public void Build_MergesExtensionRecordSizeIntoBase_InAnyOrder()
    {
        var root = Build(@"C:\",
            File(61, 0, "", 5000 * MB, baseRec: 60),           // extension seen before its base
            RootRec, File(60, 5, "huge.vhdx", 0),
            File(62, 0, "", 123, baseRec: 999));               // extension of a missing base: ignored

        var f = Assert.Single(root.LargeFiles);
        Assert.Equal("huge.vhdx", f.Name); Assert.Equal(5000 * MB, f.SizeBytes);
        Assert.Equal(1, root.FileCount); Assert.Equal(5000 * MB, root.SizeBytes);
    }

    [Fact] public void Build_TakesNameFromExtensionRecord_WhenBaseHasNone()
    {
        var root = Build(@"C:\", RootRec, File(70, 0, "", 40), File(71, 5, "many-links.txt", 0, baseRec: 70));
        Assert.Equal(1, root.FileCount); Assert.Equal(40, root.SizeBytes);
    }

    [Fact] public void Build_CountsOfflineAndRecallOnAccessFilesAsZeroBytes_ButStillCountsThem()
    {
        var root = Build(@"C:\", RootRec,
            File(30, 5, "offline.bin", 5000, FileAttributes.Offline),
            File(31, 5, "cloud.bin", 7 * MB, RecallOnDataAccess),
            File(32, 5, "symlink-file", 0, FileAttributes.ReparsePoint));
        Assert.Equal(0, root.SizeBytes); Assert.Equal(3, root.FileCount);
        Assert.Equal(3, root.SmallFilesCount); Assert.Empty(root.LargeFiles);
    }

    [Fact] public void Build_ExcludesReparsePointDirectories_WithTheirSubtree()
    {
        var root = Build(@"C:\", RootRec,
            Dir(70, 5, "junction", FileAttributes.ReparsePoint), Dir(71, 70, "inner"),
            File(72, 71, "deep.bin", 1000), File(73, 70, "direct.bin", 1000),
            Dir(74, 5, "normal"), File(75, 74, "ok.bin", 10));
        Assert.Equal("normal", Assert.Single(root.Children).Name);
        Assert.Equal(10, root.SizeBytes); Assert.Equal(1, root.FileCount);
    }

    [Fact] public void Build_IgnoresOrphans_NotInUseRecords_Cycles_AndNamelessRecords()
    {
        var root = Build(@"C:\", RootRec,
            File(30, 999, "orphan.bin", 100),                       // parent missing
            File(31, 32, "under-a-file.bin", 100), File(32, 5, "plain.txt", 1), // parent is a file
            File(33, 5, "deleted.bin", 100, inUse: false),
            Dir(34, 5, "deleted-dir", inUse: false), File(35, 34, "in-deleted.bin", 100),
            Dir(80, 81, "c1"), Dir(81, 80, "c2"), File(82, 80, "cycle.bin", 100),
            Dir(83, 83, "self"), File(84, 83, "self.bin", 100),
            File(85, 5, "", 100));
        Assert.Empty(root.Children);
        Assert.Equal(1, root.SizeBytes); Assert.Equal(1, root.FileCount);
    }

    [Fact] public void Build_ReturnsSubtree_ForNonRootPath_WithFullPathsFromVolumeRoot()
    {
        var root = Build(@"c:\users\U\", RootRec,
            Dir(20, 5, "Users"), Dir(21, 20, "u"), Dir(22, 21, "Docs"),
            File(40, 22, "a.pdf", 3 * MB), File(41, 21, "n.txt", 5), File(42, 20, "outside.bin", 999));

        Assert.Equal("u", root.Name); Assert.Equal(@"C:\Users\u", root.FullPath); Assert.Null(root.Parent);
        Assert.Equal(3 * MB + 5, root.SizeBytes); Assert.Equal(2, root.FileCount);
        var docs = Assert.Single(root.Children);
        Assert.Equal(@"C:\Users\u\Docs", docs.FullPath);
        Assert.Equal(@"C:\Users\u\Docs\a.pdf", Assert.Single(docs.LargeFiles).FullPath);
    }

    [Fact] public void Build_Throws_WhenRootPathNotFound_OrBehindReparsePoint()
    {
        Assert.Throws<DirectoryNotFoundException>(() => Build(@"C:\Nope", RootRec, Dir(20, 5, "Users")));
        Assert.Throws<DirectoryNotFoundException>(() => Build(@"C:\j\inner", RootRec,
            Dir(20, 5, "j", FileAttributes.ReparsePoint), Dir(21, 20, "inner")));
        Assert.Throws<DirectoryNotFoundException>(() => Build(@"D:\Users", RootRec, Dir(20, 5, "Users")));
    }

    [Fact] public void Build_Throws_WhenRootRecordMissing()
        => Assert.Throws<InvalidDataException>(() => Build(@"C:\", Dir(20, 5, "Users")));
}
