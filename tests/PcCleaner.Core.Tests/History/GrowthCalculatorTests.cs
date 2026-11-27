using PcCleaner.Core.History;

namespace PcCleaner.Core.Tests.History;

public class GrowthCalculatorTests
{
    private const long Mb = 1024L * 1024;
    private const long Gb = 1024L * Mb;
    private const string Root = @"C:\";

    private static SnapshotHeader H(long id, string scanner, bool elevated = false) =>
        new(id, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(id), 0, 0, scanner, SnapshotKind.Manual, elevated);

    private static SnapshotData D(Dictionary<string, long> folders, params string[] skipped) =>
        new(new Dictionary<string, long>(folders, StringComparer.OrdinalIgnoreCase), skipped);

    private static SnapshotData Empty() => D([]);

    // ---- PickPair ----

    [Fact]
    public void PickPair_SingleSnapshot_NoteSingle()
    {
        var pair = GrowthCalculator.PickPair([H(1, "FolderWalk")], out var note);
        Assert.Null(pair);
        Assert.Equal(GrowthNote.Single, note);
    }

    [Fact]
    public void PickPair_Empty_NoteSingle()
    {
        var pair = GrowthCalculator.PickPair([], out var note);
        Assert.Null(pair);
        Assert.Equal(GrowthNote.Single, note);
    }

    [Fact]
    public void PickPair_SameFamily_UsesOldestAndNewest()
    {
        var list = new[] { H(1, "FolderWalk"), H(2, "FolderWalk"), H(3, "FolderWalk") };
        var pair = GrowthCalculator.PickPair(list, out var note);
        Assert.Equal(GrowthNote.None, note);
        Assert.Equal(1, pair!.Value.A.Id);
        Assert.Equal(3, pair.Value.B.Id);
    }

    [Fact]
    public void PickPair_MixedFamilies_UsesOnlyLatestFamily()
    {
        var list = new[] { H(1, "FolderWalk"), H(2, "MFT"), H(3, "FolderWalk"), H(4, "MFT") };
        var pair = GrowthCalculator.PickPair(list, out var note);
        Assert.Equal(GrowthNote.None, note);
        Assert.Equal(2, pair!.Value.A.Id);
        Assert.Equal(4, pair.Value.B.Id);
    }

    [Fact]
    public void PickPair_SameFamilyDifferentElevation_NotPaired()
    {
        var list = new[] { H(1, "FolderWalk", false), H(2, "FolderWalk", true) };
        var pair = GrowthCalculator.PickPair(list, out var note);
        Assert.Null(pair);
        Assert.Equal(GrowthNote.NoComparable, note);
    }

    [Fact]
    public void PickPair_NoSameFamilyPartner_NoComparable()
    {
        var list = new[] { H(1, "FolderWalk"), H(2, "FolderWalk"), H(3, "MFT") };
        var pair = GrowthCalculator.PickPair(list, out var note);
        Assert.Null(pair);
        Assert.Equal(GrowthNote.NoComparable, note);
    }

    // ---- Compute ----

    [Fact]
    public void Compute_DescendsToDominantChild()
    {
        var b = D(new()
        {
            [@"C:\Users"] = 10 * Gb,
            [@"C:\Users\u"] = 9 * Gb + 900 * Mb,
            [@"C:\Users\u\AppData"] = 9 * Gb + 500 * Mb,
            [@"C:\Users\u\AppData\Local"] = 9 * Gb + 200 * Mb,
            [@"C:\Users\u\AppData\Local\Docker"] = 9 * Gb,
            [@"C:\Users\u\AppData\Local\Docker\wsl"] = 9 * Gb,
        });
        var rows = GrowthCalculator.Compute(Empty(), b, Root);
        var row = Assert.Single(rows);
        Assert.Equal(@"C:\Users\u\AppData\Local\Docker\wsl", row.Path);
        Assert.Equal(9 * Gb, row.DeltaBytes);
    }

    [Fact]
    public void Compute_SpreadGrowth_ListsChildren()
    {
        var b = D(new()
        {
            [@"C:\Data"] = 2 * Gb,
            [@"C:\Data\a"] = Gb,
            [@"C:\Data\b"] = Gb,
        });
        var rows = GrowthCalculator.Compute(Empty(), b, Root);
        Assert.Equal(2, rows.Count);
        Assert.Equal([@"C:\Data\a", @"C:\Data\b"], rows.Select(r => r.Path).Order().ToArray());
    }

    [Fact]
    public void Compute_BelowHundredMb_Excluded()
    {
        var b = D(new() { [@"C:\Small"] = 100 * Mb - 1 });
        Assert.Empty(GrowthCalculator.Compute(Empty(), b, Root));
    }

    [Fact]
    public void Compute_NewFolder_CountsFromZero()
    {
        var b = D(new() { [@"C:\New"] = 300 * Mb });
        var row = Assert.Single(GrowthCalculator.Compute(Empty(), b, Root));
        Assert.Equal(@"C:\New", row.Path);
        Assert.Equal(300 * Mb, row.DeltaBytes);
    }

    [Fact]
    public void Compute_DifferentSkippedUnder_Excluded()
    {
        var a = D(new() { [@"C:\Windows"] = 0, [@"C:\Users"] = 0 }, @"C:\Windows\X");
        var b = D(new() { [@"C:\Windows"] = Gb, [@"C:\Users"] = Gb });
        var rows = GrowthCalculator.Compute(a, b, Root);
        Assert.DoesNotContain(rows, r => r.Path == @"C:\Windows");
        Assert.Contains(rows, r => r.Path == @"C:\Users");
    }

    [Fact]
    public void Compute_SkippedAncestorInOneSnapshot_Excluded()
    {
        var a = D(new() { [@"C:\Users\x"] = 0 }, @"C:\Windows");
        var b = D(new() { [@"C:\Windows\System32"] = Gb, [@"C:\Users\x"] = Gb });
        var rows = GrowthCalculator.Compute(a, b, Root);
        Assert.DoesNotContain(rows, r => r.Path == @"C:\Windows\System32");
        Assert.Contains(rows, r => r.Path == @"C:\Users\x");
    }

    [Fact]
    public void Compute_TopTenByDelta()
    {
        var f = new Dictionary<string, long>();
        for (var i = 1; i <= 15; i++) f[$@"C:\F{i:00}"] = (200 + i) * Mb;
        var rows = GrowthCalculator.Compute(Empty(), D(f), Root);
        Assert.Equal(10, rows.Count);
        Assert.Equal(rows.OrderByDescending(r => r.DeltaBytes).ToList(), rows.ToList());
        Assert.Equal(@"C:\F15", rows[0].Path);
    }

    [Fact]
    public void Compute_ShrinkOnly_Empty()
    {
        var a = D(new() { [@"C:\Big"] = 5 * Gb });
        var b = D(new() { [@"C:\Big"] = Gb });
        Assert.Empty(GrowthCalculator.Compute(a, b, Root));
    }
}
