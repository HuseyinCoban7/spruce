using PcCleaner.Core.Scanning;

namespace PcCleaner.Core.Tests.Fakes;

/// <summary>
/// Deterministic tree under C:\ : Windows(500), Users\u\Documents\a.bin(300), big.iso(800, large file). Root = 1600.
/// </summary>
public sealed class FakeScanner : IDiskScanner
{
    private readonly Task? _gate;
    private readonly Exception? _fail;
    private readonly IReadOnlyList<ScanProgress> _progress;

    public FakeScanner(Task? gate = null, Exception? fail = null, IReadOnlyList<ScanProgress>? progress = null)
    {
        _gate = gate; _fail = fail; _progress = progress ?? [];
    }

    public string Name => "fake";

    public static readonly DateTime BigIsoLastUsedUtc = new(2024, 5, 17, 10, 0, 0, DateTimeKind.Utc);

    private static void Put(DirNode node, int category, int age, long bytes)
    {
        for (var n = node; n is not null; n = n.Parent) { n.CategoryBytes[category] += bytes; n.AgeBytes[age] += bytes; }
    }

    public static DirNode BuildTree()
    {
        var root = Dir("C:", @"C:\", null, 1600, 4);
        Dir("Windows", @"C:\Windows", root, 500, 2);
        var users = Dir("Users", @"C:\Users", root, 300, 1);
        var u = Dir("u", @"C:\Users\u", users, 300, 1);
        var docs = Dir("Documents", @"C:\Users\u\Documents", u, 300, 1);
        docs.LargeFiles.Add(new FileEntry("a.bin", @"C:\Users\u\Documents\a.bin", 300));
        root.LargeFiles.Add(new FileEntry("big.iso", @"C:\big.iso", 800) { LastUsedUtc = BigIsoLastUsedUtc });
        root.SmallFilesBytes = 0;
        // Breakdown arrays are consistent: every node's arrays sum to its SizeBytes.
        Put(root.Children[0], 1, 4, 500);   // Windows
        Put(docs, 2, 0, 300);               // Users\u\Documents
        Put(root, 3, 2, 800);               // big.iso (directly in root)
        root.Children[0].NewestWriteUtc = new DateTime(2025, 3, 1, 8, 30, 0, DateTimeKind.Utc);
        return root;
    }

    private static DirNode Dir(string name, string path, DirNode? parent, long size, long files)
    {
        var d = new DirNode { Name = name, FullPath = path, Parent = parent, SizeBytes = size, FileCount = files };
        parent?.Children.Add(d);
        return d;
    }

    public async Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        foreach (var p in _progress) progress?.Report(p);
        if (_gate is not null) await _gate;
        if (_fail is not null) throw _fail;
        return new ScanResult(BuildTree(), new[] { @"C:\skipped1", @"C:\skipped2" }, TimeSpan.FromMilliseconds(1234), Name);
    }
}
