using PcCleaner.Core.Scanning;
using PcCleaner.Core.Scanning.Mft;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Scanning;

public class MftTreeBuilderTests
{
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;
    private const long MB = 1_048_576;

    private static readonly DateTime Now = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);

    private static MftRecord File(ulong n, ulong parent, string name, long size, FileAttributes a = 0, bool inUse = true, ulong baseRec = 0,
                                  long write = 0, long access = 0)
        => new(n, parent, name, false, size, inUse, baseRec, a, write, access);

    private static MftRecord Dir(ulong n, ulong parent, string name, FileAttributes a = 0, bool inUse = true)
        => new(n, parent, name, true, 0, inUse, 0, a, 0, 0);

    private static DateTime DaysAgo(double days) => Now.AddDays(-days);
    private static long Ft(DateTime utc) => utc.ToFileTimeUtc();

    private static readonly MftRecord RootRec = Dir(5, 5, ".");

    private static DirNode Build(string rootPath, params MftRecord[] records)
        => MftTreeBuilder.Build(records, @"C:\", rootPath, 0, Now);

    private static IEnumerable<DirNode> All(DirNode n) => n.Children.SelectMany(All).Prepend(n);

    private static void AssertInvariants(DirNode root)
    {
        foreach (var n in All(root))
        {
            Assert.True(n.CategoryBytes.Sum() == n.SizeBytes, $"CategoryBytes sum != SizeBytes at {n.FullPath}");
            Assert.True(n.AgeBytes.Sum() == n.SizeBytes, $"AgeBytes sum != SizeBytes at {n.FullPath}");
        }
    }

    private static long Cat(DirNode n, FileCategory c) => n.CategoryBytes[(int)c];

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

    [Fact] public void Build_FillsCategoryAgeNewestWriteAndMarkers()
    {
        var mp4Write = DaysAgo(400);
        var pdfWrite = DaysAgo(2);
        var root = Build(@"C:\", RootRec,
            Dir(20, 5, "proj"),
            File(30, 20, "package.json", 200, write: Ft(DaysAgo(10)), access: Ft(DaysAgo(10))),
            File(31, 20, "a.mp4", 2 * MB, write: Ft(mp4Write), access: Ft(DaysAgo(500))),
            File(32, 20, "b.pdf", 500, write: Ft(pdfWrite), access: Ft(DaysAgo(3))));

        var proj = Assert.Single(root.Children);
        Assert.True(proj.HasProjectMarker);
        Assert.False(root.HasProjectMarker);

        foreach (var n in new[] { proj, root })
        {
            Assert.Equal(2 * MB, Cat(n, FileCategory.Video));
            Assert.Equal(500, Cat(n, FileCategory.Document));
            Assert.Equal(200, Cat(n, FileCategory.Developer));
            Assert.Equal(700, n.AgeBytes[0]);
            Assert.Equal(2 * MB, n.AgeBytes[AgeBuckets.Count - 1]);
            Assert.Equal(pdfWrite, n.NewestWriteUtc);
            Assert.Equal(n.SizeBytes, n.CategoryBytes.Sum());
            Assert.Equal(n.SizeBytes, n.AgeBytes.Sum());
        }
        Assert.Equal(mp4Write, Assert.Single(proj.LargeFiles).LastUsedUtc); // write is newer than access
    }

    [Fact] public void Build_InvalidTimes_AreBucketZero_AndIgnoredForNewest()
    {
        var root = Build(@"C:\", RootRec,
            File(30, 5, "zero.bin", 100, write: 0, access: 0),
            File(31, 5, "y1601.bin", 200, write: 1, access: 1),
            File(32, 5, "negative.bin", 300, write: -5, access: long.MinValue),
            File(33, 5, "beyond-max.bin", 2 * MB, write: long.MaxValue, access: DateTime.MaxValue.ToFileTimeUtc() + 1));

        Assert.Equal(2 * MB + 600, root.AgeBytes[0]);
        Assert.Equal(2 * MB + 600, root.SizeBytes);
        Assert.Equal(DateTime.MinValue, root.NewestWriteUtc);
        Assert.Equal(DateTime.MinValue, Assert.Single(root.LargeFiles).LastUsedUtc);
        AssertInvariants(root);
    }

    [Fact] public void Build_CloudFile_ContributesNothing()
    {
        var t = Ft(DaysAgo(1));
        var root = Build(@"C:\", RootRec,
            Dir(20, 5, "od"),
            File(30, 20, "offline.mp4", 5000, FileAttributes.Offline, write: t, access: t),
            File(31, 20, "cloud.pdf", 7 * MB, RecallOnDataAccess, write: t, access: t),
            File(32, 20, "package.json", 10, RecallOnDataAccess, write: t, access: t));

        var od = Assert.Single(root.Children);
        foreach (var n in new[] { od, root })
        {
            Assert.All(n.CategoryBytes, b => Assert.Equal(0, b));
            Assert.All(n.AgeBytes, b => Assert.Equal(0, b));
            Assert.Equal(DateTime.MinValue, n.NewestWriteUtc);
            Assert.Equal(0, n.SizeBytes); Assert.Equal(3, n.FileCount);
        }
        Assert.Equal(3, od.SmallFilesCount); Assert.Empty(od.LargeFiles);
        Assert.True(od.HasProjectMarker); // the name still counts, as in the folder walk
    }

    [Fact] public void Build_HardLinkedFile_CountedOnceInStats()
    {
        var w = DaysAgo(5);
        var raw = new MftRecordBuilder().InUse().Number(50).StandardInfo(0, w, DaysAgo(6))
            .FileName(20, "a.dll").FileName(21, "b.dll").Data(false, 2 * MB).Build();
        var rec = MftRecordParser.Parse(raw, 512)!;
        var root = Build(@"C:\", RootRec, Dir(20, 5, "WinSxS"), Dir(21, 5, "System32"), rec);

        var sxs = root.Children.Single(c => c.Name == "WinSxS");
        var sys32 = root.Children.Single(c => c.Name == "System32");
        Assert.Equal(2 * MB, Cat(root, FileCategory.Application)); Assert.Equal(2 * MB, root.CategoryBytes.Sum());
        Assert.Equal(2 * MB, root.AgeBytes[0]); Assert.Equal(w, root.NewestWriteUtc);
        Assert.Equal(2 * MB, Cat(sxs, FileCategory.Application)); Assert.Equal(w, sxs.NewestWriteUtc);
        Assert.Equal(w, Assert.Single(sxs.LargeFiles).LastUsedUtc);
        Assert.Equal(0, sys32.CategoryBytes.Sum()); Assert.Equal(DateTime.MinValue, sys32.NewestWriteUtc);
        AssertInvariants(root);
    }

    [Fact] public void Build_ExtensionRecord_AddsSizeToBaseStats_ButNotItsTimes()
    {
        var baseWrite = DaysAgo(200);
        var root = Build(@"C:\",
            File(61, 0, "", 5000 * MB, baseRec: 60, write: Ft(DaysAgo(1)), access: Ft(DaysAgo(1))), // extension seen first
            RootRec, File(60, 5, "huge.vhdx", 0, write: Ft(baseWrite), access: Ft(baseWrite)));

        Assert.Equal(5000 * MB, Cat(root, FileCategory.Archive));
        Assert.Equal(5000 * MB, root.AgeBytes[3]); // 180..364 days
        Assert.Equal(baseWrite, root.NewestWriteUtc);
        Assert.Equal(baseWrite, Assert.Single(root.LargeFiles).LastUsedUtc);
        AssertInvariants(root);
    }

    [Fact] public void Build_ProjectMarkers_ComeFromDirectChildrenOnly_AndSkipReparseDirectories()
    {
        var root = Build(@"C:\", RootRec,
            Dir(20, 5, "gitdir"), Dir(21, 20, ".git"),
            Dir(22, 5, "submodule"), File(40, 22, ".git", 30),
            Dir(23, 5, "junctioned"), Dir(24, 23, ".idea", FileAttributes.ReparsePoint),
            Dir(25, 5, "outer"), Dir(26, 25, "inner"), File(41, 26, "Cargo.toml", 5),
            Dir(27, 5, "ideafile"), File(42, 27, ".idea", 5),
            Dir(28, 5, "sln"), File(43, 28, "App.SLN", 5),
            Dir(29, 5, "dosonly"), File(44, 29, "", 5));

        bool Marked(string name) => root.Children.Single(c => c.Name == name).HasProjectMarker;
        Assert.True(Marked("gitdir"));
        Assert.True(Marked("submodule"));
        Assert.False(Marked("junctioned"));
        Assert.False(Marked("outer"));
        Assert.True(root.Children.Single(c => c.Name == "outer").Children.Single().HasProjectMarker);
        Assert.False(Marked("ideafile"));
        Assert.True(Marked("sln"));
        Assert.False(Marked("dosonly"));
        Assert.False(root.HasProjectMarker);
    }

    [Fact] public void Build_Subtree_StatsAndMarkersIgnoreFilesOutsideIt()
    {
        var root = Build(@"C:\Users\u", RootRec,
            Dir(20, 5, "Users"), Dir(21, 20, "u"),
            File(40, 21, "notes.txt", 50, write: Ft(DaysAgo(40)), access: Ft(DaysAgo(40))),
            File(41, 20, "package.json", 999, write: Ft(DaysAgo(1)), access: Ft(DaysAgo(1))));

        Assert.False(root.HasProjectMarker);
        Assert.Equal(50, Cat(root, FileCategory.Document)); Assert.Equal(50, root.AgeBytes[1]);
        Assert.Equal(DaysAgo(40), root.NewestWriteUtc);
        AssertInvariants(root);
    }

    [Fact] public void Build_EveryNode_CategoryAndAgeSumsEqualSize_InMixedTree()
    {
        var link = MftRecordParser.Parse(new MftRecordBuilder().InUse().Number(90).StandardInfo(0, DaysAgo(100), DaysAgo(20))
            .FileName(21, "shared.dll").FileName(22, "shared-copy.dll").Data(false, 3 * MB).Build(), 512)!;
        var root = Build(@"C:\", RootRec,
            Dir(20, 5, "Users"), Dir(21, 20, "u"), Dir(22, 21, "Docs"), Dir(23, 22, "deep"),
            File(40, 21, "movie.mkv", 700 * MB, write: Ft(DaysAgo(800)), access: Ft(DaysAgo(800))),
            File(41, 22, "cv.docx", 40_000, write: Ft(DaysAgo(60)), access: Ft(DaysAgo(45))),
            File(42, 23, "noext", 7, write: Ft(DaysAgo(150))),
            File(43, 23, "photo.jpg", 4 * MB, write: Ft(DaysAgo(300)), access: Ft(DaysAgo(1))),
            File(44, 5, "pagefile.sys", 8 * MB, FileAttributes.System, write: Ft(Now.AddDays(3))), // future time
            File(45, 22, "cloud.mp4", 900 * MB, RecallOnDataAccess, write: Ft(DaysAgo(2))),
            Dir(46, 21, "link", FileAttributes.ReparsePoint), File(47, 46, "hidden.iso", 50 * MB, write: Ft(DaysAgo(1))),
            File(48, 23, "big.vhdx", 0, write: Ft(DaysAgo(10)), access: Ft(DaysAgo(10))),
            File(49, 0, "", 123 * MB, baseRec: 48, write: Ft(DaysAgo(0.5))),
            File(50, 21, "zero-time.txt", 9),
            link);

        AssertInvariants(root);
        Assert.Equal(700 * MB + 40_000 + 7 + 4 * MB + 8 * MB + 123 * MB + 3 * MB + 9, root.SizeBytes);
        Assert.Equal(Now.AddDays(3), root.NewestWriteUtc);
        var u = root.Children.Single().Children.Single();
        Assert.Equal(DaysAgo(10), u.NewestWriteUtc);
        Assert.DoesNotContain(u.Children, c => c.Name == "link");
    }
}
