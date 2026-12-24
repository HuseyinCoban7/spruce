using PcCleaner.Core.Suggestions;
using PcCleaner.Core.Tests.Fakes;

namespace PcCleaner.Core.Tests.Suggestions;

public class SuggestionEngineTests : IDisposable
{
    private const long MB = SuggestionRig.MB;
    private readonly SuggestionRig _rig = new();
    public void Dispose() => _rig.Dispose();

    private static SuggestionItem ByName(SuggestionSet set, string name) => set.Items.Single(i => i.Name == name);

    [Fact]
    public void Build_FlagsItemsTooLargeForBin_AndUnselectsThem()
    {
        _rig.Bin.Capacity = 100 * MB;
        _rig.T.Dir(Path.Combine(_rig.Roaming, "Postman"), 50 * MB, _rig.Old);
        _rig.T.Dir(Path.Combine(_rig.Roaming, "Photoshop"), 200 * MB, _rig.Old);
        _rig.T.File(Path.Combine(_rig.Data, "huge.iso"), 300 * MB, _rig.Old);

        var set = _rig.Engine().Build(_rig.Scan());

        Assert.Equal(1, set.Generation);
        var fits = ByName(set, "Postman");
        Assert.False(fits.TooLargeForRecycleBin);
        Assert.True(fits.DefaultSelected);
        var big = ByName(set, "Photoshop");
        Assert.True(big.TooLargeForRecycleBin);
        Assert.False(big.DefaultSelected);
        Assert.True(ByName(set, "huge.iso").TooLargeForRecycleBin);
        Assert.All(set.Items, i => Assert.StartsWith("g1-", i.Id));
        Assert.Equal(set.Items.Count, set.Items.Select(i => i.Id).Distinct().Count());
        Assert.Equal(7_000, set.RecycleBinBytes);
        Assert.Equal(3, set.RecycleBinCount);
    }

    [Fact]
    public void Build_UnknownCapacity_IsTooLarge()
    {
        _rig.Bin.Capacity = null;
        _rig.T.Dir(Path.Combine(_rig.Roaming, "Postman"), 50 * MB, _rig.Old);

        var item = Assert.Single(_rig.Engine().Build(_rig.Scan()).Items);

        Assert.True(item.TooLargeForRecycleBin);
        Assert.False(item.DefaultSelected);
    }

    [Fact]
    public void Build_DetectorThrows_TreatsThatCategoryAsEmpty()
    {
        _rig.Programs = new ThrowingInstalledPrograms();
        _rig.T.Dir(Path.Combine(_rig.Roaming, "Postman"), 50 * MB, _rig.Old);
        _rig.T.File(Path.Combine(_rig.Data, "old.iso"), 150 * MB, _rig.Old);

        var set = _rig.Engine().Build(_rig.Scan());

        var item = Assert.Single(set.Items);
        Assert.Equal(SuggestionCategory.StaleFiles, item.Category);
    }

    [Fact]
    public void Build_IncludesCaches_NeverTooLarge()
    {
        _rig.Bin.Capacity = 1;
        _rig.TempFile("old.tmp", 4_000);

        var item = Assert.Single(_rig.Engine().Build(_rig.Scan()).Items);

        Assert.Equal(SuggestionCategory.Caches, item.Category);
        Assert.Equal(4_000, item.SizeBytes);
        Assert.False(item.TooLargeForRecycleBin);
        Assert.True(item.DefaultSelected);
    }

    [Fact]
    public void Clean_UnknownOrOldGenerationId_Throws()
    {
        _rig.T.Dir(Path.Combine(_rig.Roaming, "Postman"), 50 * MB, _rig.Old);
        var engine = _rig.Engine();
        var first = engine.Build(_rig.Scan());
        var second = engine.Build(_rig.Scan());
        Assert.Equal(2, second.Generation);

        Assert.Throws<StaleSuggestionsException>(() => engine.Clean([first.Items[0].Id], false, null, CancellationToken.None));
        Assert.Throws<StaleSuggestionsException>(() => engine.Clean(["g2-999"], false, null, CancellationToken.None));
        Assert.Throws<StaleSuggestionsException>(() => engine.Clean(["bogus"], false, null, CancellationToken.None));
        Assert.False(_rig.Bin.Entered.IsSet);
        Assert.NotNull(engine.Current); // a rejected request changes nothing
    }

    [Fact]
    public void Clean_AfterClean_IdsAreStale_AndCurrentIsNull()
    {
        var dir = _rig.Leftover(_rig.Roaming, "Postman");
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());

        engine.Clean([set.Items[0].Id], false, null, CancellationToken.None);

        Assert.Null(engine.Current);
        Assert.Throws<StaleSuggestionsException>(() => engine.Clean([set.Items[0].Id], false, null, CancellationToken.None));
        Assert.Equal([dir], _rig.Bin.Sent);
    }

    [Fact]
    public void Clean_LeftoverWrittenSinceScan_IsSkippedAsChanged()
    {
        var dir = _rig.Leftover(_rig.Roaming, "Postman");
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        // used after the scan: a brand-new file deep inside
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        File.WriteAllText(Path.Combine(dir, "sub", "new.txt"), "fresh");

        var r = engine.Clean([ByName(set, "Postman").Id], false, null, CancellationToken.None);

        Assert.Equal([new CleanSkip("Postman", "changed")], r.Skipped);
        Assert.Equal(0, r.Cleaned);
        Assert.Equal(0, r.FreedBytes);
        Assert.False(_rig.Bin.Entered.IsSet);
    }

    [Fact]
    public void Clean_LeftoverThatBecameProject_IsSkippedAsChanged()
    {
        var inside = _rig.Leftover(_rig.Roaming, "Postman");
        var below = _rig.Leftover(_rig.Roaming, "Slack");
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        // old timestamps: only the marker itself can make these "changed"
        _rig.Tree.File(Path.GetRelativePath(_rig.Tree.Root, Path.Combine(inside, "package.json")), 10, _rig.Old, _rig.Old);
        _rig.Tree.File(Path.GetRelativePath(_rig.Tree.Root, Path.Combine(below, "deep", "app.csproj")), 10, _rig.Old, _rig.Old);

        var r = engine.Clean([ByName(set, "Postman").Id, ByName(set, "Slack").Id], false, null, CancellationToken.None);

        Assert.Equal(2, r.Skipped.Count);
        Assert.All(r.Skipped, s => Assert.Equal("changed", s.Reason));
        Assert.False(_rig.Bin.Entered.IsSet);
    }

    [Fact]
    public void Clean_LeftoverUnderNewProjectAncestor_IsSkippedAsChanged()
    {
        _rig.Leftover(_rig.Roaming, "Postman");
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        Directory.CreateDirectory(Path.Combine(_rig.Roaming, ".git")); // Roaming became a repository

        var r = engine.Clean([set.Items[0].Id], false, null, CancellationToken.None);

        Assert.Equal([new CleanSkip("Postman", "changed")], r.Skipped);
        Assert.False(_rig.Bin.Entered.IsSet);
    }

    [Fact]
    public void ProfileRootMarker_DoesNotBlockLeftoversOrStaleFiles()
    {
        // R14: an accidental .git in the home folder, present at scan time and at clean time
        Directory.CreateDirectory(Path.Combine(_rig.Profile, ".git"));
        _rig.T.Dir(_rig.Profile, projectMarker: true);
        var postman = _rig.Leftover(_rig.Roaming, "Postman");
        var iso = _rig.StaleFile(Path.Combine(_rig.Profile, "Downloads"), "old.iso");
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        Assert.Equal(["Postman", "old.iso"], set.Items.Select(i => i.Name));

        var r = engine.Clean(set.Items.Select(i => i.Id).ToList(), personalConfirmed: true, null, CancellationToken.None);

        Assert.Empty(r.Skipped);
        Assert.Equal(new[] { postman, iso }.Order(), _rig.Bin.Sent.Order());
    }

    [Fact]
    public void Clean_StaleFileDirectlyInProfile_AfterProfileBecameProject_IsChanged()
    {
        _rig.StaleFile(_rig.Profile, "home.iso");
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        Directory.CreateDirectory(Path.Combine(_rig.Profile, ".git")); // a broad root's marker still covers its own files

        var r = engine.Clean([set.Items[0].Id], false, null, CancellationToken.None);

        Assert.Equal([new CleanSkip("home.iso", "changed")], r.Skipped);
        Assert.False(_rig.Bin.Entered.IsSet);
    }

    [Fact]
    public void Clean_ProductionLiveWalk_UpToDriveRoot_RecyclesUnchangedItems()
    {
        // LiveMarkerFloor = null: ancestors are checked up to the real C:\. The broad roots are the real profile,
        // Users and C:\ (R14), so a marker in this machine's own home folder (if any) does not block the sandbox.
        var leftoverEnv = new FakeEnvironmentInfo
        {
            UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            RoamingAppData = _rig.Roaming,
            LocalAppData = _rig.Env.LocalAppData,
            ProgramData = _rig.ProgramData,
        };
        var postman = _rig.Leftover(_rig.Roaming, "Postman");
        var iso = _rig.StaleFile(_rig.Data, "old.iso");
        var engine = _rig.Engine(leftoverEnv, sandboxFloor: false);
        var set = engine.Build(_rig.Scan());
        Assert.Equal(2, set.Items.Count);

        var r = engine.Clean(set.Items.Select(i => i.Id).ToList(), false, null, CancellationToken.None);

        Assert.Empty(r.Skipped);
        Assert.Equal(new[] { postman, iso }.Order(), _rig.Bin.Sent.Order());
    }

    [Fact]
    public void Clean_ProductionLiveWalk_StillSeesNewSandboxMarker()
    {
        var leftoverEnv = new FakeEnvironmentInfo
        {
            UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            RoamingAppData = _rig.Roaming,
            LocalAppData = _rig.Env.LocalAppData,
            ProgramData = _rig.ProgramData,
        };
        _rig.Leftover(_rig.Roaming, "Postman");
        var engine = _rig.Engine(leftoverEnv, sandboxFloor: false);
        var set = engine.Build(_rig.Scan());
        File.WriteAllText(Path.Combine(_rig.Tree.Root, "pom.xml"), ""); // the sandbox root became a project

        var r = engine.Clean([set.Items[0].Id], false, null, CancellationToken.None);

        Assert.Equal([new CleanSkip("Postman", "changed")], r.Skipped);
        Assert.False(_rig.Bin.Entered.IsSet);
    }

    [Fact]
    public void Clean_LeftoverReplacedByJunction_IsSkippedAsChanged()
    {
        var dir = _rig.Leftover(_rig.Roaming, "Postman");
        Directory.CreateDirectory(Path.Combine(_rig.Tree.Root, "elsewhere"));
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        Directory.Delete(dir, true);
        _rig.Tree.Junction(Path.GetRelativePath(_rig.Tree.Root, dir), "elsewhere");

        var r = engine.Clean([set.Items[0].Id], false, null, CancellationToken.None);

        Assert.Equal([new CleanSkip("Postman", "changed")], r.Skipped);
        Assert.False(_rig.Bin.Entered.IsSet);
    }

    [Fact]
    public void Clean_StaleFileUsedSinceScan_IsSkippedAsChanged()
    {
        var path = _rig.StaleFile(_rig.Data, "old.iso");
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        File.SetLastAccessTimeUtc(path, DateTime.UtcNow);

        var r = engine.Clean([set.Items[0].Id], false, null, CancellationToken.None);

        Assert.Equal([new CleanSkip("old.iso", "changed")], r.Skipped);
        Assert.False(_rig.Bin.Entered.IsSet);
    }

    [Fact]
    public void Clean_RequiresAdminWithoutElevation_IsSkipped()
    {
        _rig.Leftover(_rig.ProgramData, "OldVendorSuite");
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        var item = Assert.Single(set.Items);
        Assert.True(item.RequiresAdmin);
        Assert.False(item.DefaultSelected);

        var r = engine.Clean([item.Id], false, null, CancellationToken.None);

        Assert.Equal([new CleanSkip("OldVendorSuite", "admin")], r.Skipped);
        Assert.False(_rig.Bin.Entered.IsSet);
    }

    [Fact]
    public void Clean_ProgramDataLeftover_WhenElevated_IsSelectedAndRecycled()
    {
        var dir = _rig.Leftover(_rig.ProgramData, "OldVendorSuite");
        _rig.Elevated = true;
        var engine = _rig.Engine();
        var item = Assert.Single(engine.Build(_rig.Scan()).Items);
        Assert.False(item.RequiresAdmin);
        Assert.True(item.DefaultSelected);

        var r = engine.Clean([item.Id], false, null, CancellationToken.None);

        Assert.Equal(1, r.Cleaned);
        Assert.Equal([dir], _rig.Bin.Sent);
    }

    // ---- Windows\Temp (R23) ----

    [Fact]
    public void Build_WindowsTemp_NotElevated_SizeUnknown_NeedsAdmin_CleanSkipsAsAdmin()
    {
        _rig.Protection = _rig.SandboxProtection();
        var file = _rig.WinTempFile("old.log", 4_000);
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());

        var item = set.Items.Single(i => i.Reason == ReasonCode.WindowsTemp);
        Assert.Equal(SuggestionCategory.Caches, item.Category);
        Assert.True(item.RequiresAdmin);
        Assert.True(item.SizeUnknown);
        Assert.Equal(0, item.SizeBytes);
        Assert.False(item.DefaultSelected);
        Assert.False(item.TooLargeForRecycleBin);

        var r = engine.Clean([item.Id], false, null, CancellationToken.None);

        Assert.Equal([new CleanSkip("Windows Temp", "admin")], r.Skipped);
        Assert.Equal(0, r.Cleaned);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Clean_WindowsTemp_Elevated_DeletedPermanently_NeverChargedToTheBinBudget()
    {
        // R19: only recycled items pay from the bin budget; Windows Temp is deleted, never recycled.
        _rig.Protection = _rig.SandboxProtection();
        _rig.Elevated = true;
        _rig.Bin.Capacity = 1_000;
        _rig.BinInfo.Bytes = 900;                          // 100 bytes of room left
        var file = _rig.WinTempFile("old.log", 5_000);
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        var item = set.Items.Single(i => i.Reason == ReasonCode.WindowsTemp);
        Assert.False(item.RequiresAdmin);
        Assert.False(item.SizeUnknown);
        Assert.True(item.DefaultSelected);
        Assert.Equal(5_000, item.SizeBytes);
        Assert.Equal(100, set.RecycleBudgetBytes);

        var r = engine.Clean([item.Id], false, null, CancellationToken.None);

        Assert.Empty(r.Skipped);
        Assert.Equal(1, r.Cleaned);
        Assert.Equal(5_000, r.FreedBytes);
        Assert.False(File.Exists(file));
        Assert.False(_rig.Bin.Entered.IsSet);
    }

    [Fact]
    public void Clean_WindowsTemp_PendingRenameAddedAfterBuild_IsKept()
    {
        // The engine re-reads the entries (and the pending-rename list) live at clean time.
        _rig.Protection = _rig.SandboxProtection();
        _rig.Elevated = true;
        var a = _rig.WinTempFile("a.log", 1_000);
        var b = _rig.WinTempFile("b.log", 2_000);
        var engine = _rig.Engine();
        var item = engine.Build(_rig.Scan()).Items.Single(i => i.Reason == ReasonCode.WindowsTemp);
        Assert.Equal(3_000, item.SizeBytes);
        _rig.PendingRenames = () => [@"\??\" + b, ""];

        var r = engine.Clean([item.Id], false, null, CancellationToken.None);

        Assert.Equal(1_000, r.FreedBytes);
        Assert.False(File.Exists(a));
        Assert.True(File.Exists(b));
    }

    [Fact]
    public void Clean_WindowsTemp_PendingRenameReadFailsAtCleanTime_DeletesNothing()
    {
        _rig.Protection = _rig.SandboxProtection();
        _rig.Elevated = true;
        var a = _rig.WinTempFile("a.log", 1_000);
        var engine = _rig.Engine();
        var item = engine.Build(_rig.Scan()).Items.Single(i => i.Reason == ReasonCode.WindowsTemp);
        _rig.PendingRenames = () => throw new IOException("registry");

        var r = engine.Clean([item.Id], false, null, CancellationToken.None);

        Assert.Equal(0, r.FreedBytes);
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void Clean_BinBudget_SkipsWhatNoLongerFits_AsBinFull()
    {
        // R19: budget = capacity − bin contents − recycled so far. 200 − 60 = 140 MB.
        _rig.Bin.Capacity = 200 * MB;
        _rig.BinInfo.Bytes = 60 * MB;
        var alpha = _rig.Leftover(_rig.Roaming, "AlphaTool", 60 * MB);   // 140 → 80
        var beta = _rig.Leftover(_rig.Roaming, "BetaTool", 50 * MB);     // 80 → 30
        _rig.Leftover(_rig.Roaming, "GammaTool", 40 * MB);               // 40 > 30: bin_full
        var delta = _rig.Leftover(_rig.Roaming, "DeltaTool", 20 * MB);   // 30 → 10: still fits
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        Assert.All(set.Items, i => Assert.False(i.TooLargeForRecycleBin)); // each fits the bin on its own

        var r = engine.Clean(set.Items.Select(i => i.Id).ToList(), false, null, CancellationToken.None);

        Assert.Equal([new CleanSkip("GammaTool", "bin_full")], r.Skipped);
        Assert.Equal(3, r.Cleaned);
        Assert.Equal(130 * MB, r.FreedBytes);
        Assert.Equal(new[] { alpha, beta, delta }.Order(), _rig.Bin.Sent.Order());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the bin cannot be read after the failure: the whole item counts as recycled
    public void Clean_BinBudget_CountsWhatAFailedRecycleMovedAnyway(bool queryFails)
    {
        // The shell can fail halfway through a folder; the part already moved is in the bin and uses its room.
        _rig.Bin.Capacity = 200 * MB;
        _rig.BinInfo.Bytes = 60 * MB;                                    // 140 MB left
        _rig.Leftover(_rig.Roaming, "AlphaTool", 60 * MB);               // fails after moving everything: 80 left
        var beta = _rig.Leftover(_rig.Roaming, "BetaTool", 50 * MB);     // 80 → 30
        _rig.Leftover(_rig.Roaming, "GammaTool", 40 * MB);               // 40 > 30: bin_full
        _rig.Bin.FailFor = "AlphaTool";
        _rig.Bin.OnFail = () => { _rig.BinInfo.Bytes = 120 * MB; _rig.BinInfo.QueryFails = queryFails; };
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());

        var r = engine.Clean(set.Items.Select(i => i.Id).ToList(), false, null, CancellationToken.None);

        Assert.Equal([new CleanSkip("AlphaTool", "failed"), new CleanSkip("GammaTool", "bin_full")], r.Skipped);
        Assert.Equal([beta], _rig.Bin.Sent);
    }

    [Fact]
    public void Clean_BinBudget_CountsMeasuredSizeWhenLargerThanScanned()
    {
        // The re-measured size (larger than the scan said) is what lands in the bin, so it is what the budget pays.
        _rig.Bin.Capacity = 100 * MB;
        _rig.BinInfo.Bytes = 0;
        var big = _rig.Leftover(_rig.Roaming, "AlphaTool", 50 * MB);    // scanned 50 MB, 90 MB on disk
        _rig.Tree.File(Path.GetRelativePath(_rig.Tree.Root, Path.Combine(big, "grown.bin")), 90 * MB, _rig.Old, _rig.Old);
        Directory.SetLastWriteTimeUtc(big, _rig.Old);
        _rig.Leftover(_rig.Roaming, "BetaTool", 20 * MB);                // 100 − 90 = 10 left: bin_full (50 left if scanned size counted)
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());

        var r = engine.Clean(set.Items.Select(i => i.Id).ToList(), false, null, CancellationToken.None);

        Assert.Equal([new CleanSkip("BetaTool", "bin_full")], r.Skipped);
        Assert.Equal([big], _rig.Bin.Sent);
    }

    [Fact]
    public void Clean_BinQueryFails_KeepsPerItemCheckOnly()
    {
        _rig.Bin.Capacity = 100 * MB;
        _rig.BinInfo.Bytes = 95 * MB;
        _rig.BinInfo.QueryFails = true; // current contents unknown: no budget, each item still has to fit the bin
        _rig.Leftover(_rig.Roaming, "AlphaTool", 60 * MB);
        _rig.Leftover(_rig.Roaming, "BetaTool", 50 * MB);
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        Assert.Null(set.RecycleBudgetBytes);

        var r = engine.Clean(set.Items.Select(i => i.Id).ToList(), false, null, CancellationToken.None);

        Assert.Empty(r.Skipped);
        Assert.Equal(2, _rig.Bin.Sent.Count);
    }

    [Fact]
    public void Clean_CachesOnly_NeverSkippedAsBinFull()
    {
        _rig.Bin.Capacity = 100;
        _rig.BinInfo.Bytes = 100; // bin "full", but caches are deleted, not recycled
        _rig.TempFile("a.tmp", 1_000);
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());

        var r = engine.Clean(set.Items.Select(i => i.Id).ToList(), false, null, CancellationToken.None);

        Assert.Empty(r.Skipped);
        Assert.Equal(1, r.Cleaned);
    }

    [Fact]
    public void Build_RecycleBudget_IsCapacityMinusBinContents_OrNullWhenUnknown()
    {
        _rig.Bin.Capacity = 200 * MB;
        _rig.BinInfo.Bytes = 60 * MB;
        Assert.Equal(140 * MB, _rig.Engine().Build(_rig.Scan()).RecycleBudgetBytes);

        _rig.BinInfo.Bytes = 300 * MB; // over capacity (policy changed meanwhile): nothing fits
        Assert.Equal(0, _rig.Engine().Build(_rig.Scan()).RecycleBudgetBytes);

        _rig.Bin.Capacity = null;
        Assert.Null(_rig.Engine().Build(_rig.Scan()).RecycleBudgetBytes);

        _rig.Bin.Capacity = 200 * MB;
        _rig.BinInfo.QueryFails = true;
        Assert.Null(_rig.Engine().Build(_rig.Scan()).RecycleBudgetBytes);
    }

    [Fact]
    public void EmptyRecycleBin_RefreshesBudget()
    {
        _rig.Bin.Capacity = 200 * MB;
        _rig.BinInfo.Bytes = 60 * MB;
        var engine = _rig.Engine();
        engine.Build(_rig.Scan());

        Assert.True(engine.EmptyRecycleBin(out _));

        Assert.Equal(200 * MB, engine.Current!.RecycleBudgetBytes);
    }

    [Fact]
    public void Clean_MapsOutcomes_AndSumsFreedBytes()
    {
        _rig.Bin.Capacity = 200 * MB;
        _rig.BinInfo.Bytes = 0; // the whole capacity is free: this test is about outcomes, not the budget (R19)
        _rig.Bin.FailFor = "FailingApp";
        var postman = _rig.Leftover(_rig.Roaming, "Postman");
        var vanished = _rig.Leftover(_rig.Roaming, "VanishedApp");
        var guarded = _rig.Leftover(_rig.Roaming, "GuardedApp");
        _rig.Leftover(_rig.Roaming, "FailingApp");
        var oldIso = _rig.StaleFile(_rig.Data, "old.iso");
        _rig.StaleFile(_rig.Data, "huge.iso", 300 * MB);
        _rig.StaleFile(_rig.Docs, "movie.mkv");
        _rig.TempFile("a.tmp", 1_000);
        _rig.TempFile("b.tmp", 2_000);
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        Directory.Delete(vanished, true);
        _rig.Protection.AddUserPath(guarded);
        var progress = new List<(int Done, int Total, string Name)>();

        var r = engine.Clean(set.Items.Select(i => i.Id).ToList(), personalConfirmed: false,
            new SyncProgress(progress), CancellationToken.None);

        Assert.Equal(3, r.Cleaned); // Postman, old.iso, Temp
        Assert.Equal(50 * MB + 150 * MB + 3_000, r.FreedBytes);
        var skipped = r.Skipped.OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
        Assert.Equal(
        [
            new CleanSkip("FailingApp", "failed"),
            new CleanSkip("GuardedApp", "protected"),
            new CleanSkip("VanishedApp", "not_found"),
            new CleanSkip("huge.iso", "too_large"),
            new CleanSkip("movie.mkv", "personal"),
        ], skipped);
        Assert.Equal(new[] { postman, oldIso }.Order(), _rig.Bin.Sent.Order());
        Assert.False(File.Exists(Path.Combine(_rig.TempDir, "a.tmp")));
        Assert.Equal(set.Items.Count, progress.Count);
        Assert.Equal(Enumerable.Range(0, set.Items.Count), progress.Select(p => p.Done));
        Assert.All(progress, p => Assert.Equal(set.Items.Count, p.Total));
    }

    [Fact]
    public void Clean_PersonalConfirmed_RecyclesPersonalStaleFile()
    {
        var movie = _rig.StaleFile(_rig.Docs, "movie.mkv");
        var engine = _rig.Engine();
        var set = engine.Build(_rig.Scan());
        Assert.True(set.Items[0].IsPersonal);

        var r = engine.Clean([set.Items[0].Id], personalConfirmed: true, null, CancellationToken.None);

        Assert.Equal(1, r.Cleaned);
        Assert.Equal([movie], _rig.Bin.Sent);
    }

    [Fact]
    public void EmptyRecycleBin_EmptiesDriveC_AndRefreshesCurrent()
    {
        var engine = _rig.Engine();
        engine.Build(_rig.Scan());

        Assert.True(engine.EmptyRecycleBin(out var error));

        Assert.Null(error);
        Assert.Equal(1, _rig.BinInfo.EmptyCalls);
        Assert.Equal(0, engine.Current!.RecycleBinBytes);
        Assert.Equal(0, engine.Current!.RecycleBinCount);
    }

    private sealed class SyncProgress(List<(int, int, string)> sink) : IProgress<(int Done, int Total, string Name)>
    {
        public void Report((int Done, int Total, string Name) value) => sink.Add(value);
    }
}
