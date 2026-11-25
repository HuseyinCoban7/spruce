using System.Collections.Concurrent;
using System.Diagnostics;

namespace PcCleaner.Core.Scanning;

public sealed class FolderWalkScanner : IDiskScanner
{
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;
    private const int ParallelDepth = 2; // daha derinde sıralı: iç içe paralellik thread patlatmasın
    private const long ProgressIntervalMs = 250;

    private static readonly EnumerationOptions EnumOptions = new()
    {
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        RecurseSubdirectories = false,
    };

    public string Name => "FolderWalk";

    public Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.Run(async () =>
        {
            var sw = Stopwatch.StartNew();
            var state = new State(progress, DateTime.UtcNow);
            var full = Path.GetFullPath(rootPath);
            var trimmed = Path.TrimEndingDirectorySeparator(full);
            var name = Path.GetFileName(trimmed);
            var root = new DirNode { Name = name.Length == 0 ? full : name, FullPath = full };
            await ScanDirAsync(root, 0, state, ct).ConfigureAwait(false);
            progress?.Report(new ScanProgress(Volatile.Read(ref state.Files), Volatile.Read(ref state.Bytes), full));
            sw.Stop();
            return new ScanResult(root, state.Skipped.ToArray(), sw.Elapsed, Name);
        }, ct);
    }

    private static async Task ScanDirAsync(DirNode node, int depth, State state, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var subDirs = new List<DirNode>();
        long ownBytes = 0, ownFiles = 0;

        try
        {
            foreach (var info in new DirectoryInfo(node.FullPath).EnumerateFileSystemInfos("*", EnumOptions))
            {
                ct.ThrowIfCancellationRequested();
                if (info is DirectoryInfo)
                {
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (ProjectMarkers.IsMarker(info.Name, true)) node.HasProjectMarker = true;
                    subDirs.Add(new DirNode { Name = info.Name, FullPath = info.FullName, Parent = node });
                    continue;
                }

                if (ProjectMarkers.IsMarker(info.Name, false)) node.HasProjectMarker = true;

                var attrs = info.Attributes;
                long size = 0;
                var isCloud = (attrs & (FileAttributes.Offline | RecallOnDataAccess)) != 0;
                if (!isCloud)
                {
                    try { size = ((FileInfo)info).Length; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                }

                var lastWriteUtc = info.LastWriteTimeUtc;
                var lastAccessUtc = info.LastAccessTimeUtc;
                if (!isCloud) NodeStats.AddFile(node, info.Name, size, lastWriteUtc, lastAccessUtc, state.NowUtc);

                if (size >= DirNode.LargeFileThresholdBytes)
                    node.LargeFiles.Add(new FileEntry(info.Name, info.FullName, size)
                    {
                        LastUsedUtc = AgeBuckets.LastUsed(lastWriteUtc, lastAccessUtc),
                    });
                else
                {
                    node.SmallFilesBytes += size;
                    node.SmallFilesCount++;
                }
                ownBytes += size;
                ownFiles++;
                state.Seen(size, node.FullPath);
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            state.Skipped.Add(node.FullPath);
        }

        node.Children.AddRange(subDirs);

        if (depth < ParallelDepth && subDirs.Count > 1)
        {
            await Parallel.ForEachAsync(subDirs,
                new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = ct },
                (child, token) => new ValueTask(ScanDirAsync(child, depth + 1, state, token))).ConfigureAwait(false);
        }
        else
        {
            foreach (var child in subDirs)
                await ScanDirAsync(child, depth + 1, state, ct).ConfigureAwait(false);
        }

        // Çocuklar bitti; toplamlar aşağıdan yukarı, yalnızca bu düğüm tarafından yazılır.
        node.SizeBytes = ownBytes;
        node.FileCount = ownFiles;
        foreach (var child in subDirs)
        {
            node.SizeBytes += child.SizeBytes;
            node.FileCount += child.FileCount;
            NodeStats.MergeChild(node, child);
        }
    }

    private sealed class State(IProgress<ScanProgress>? progress, DateTime nowUtc)
    {
        public DateTime NowUtc { get; } = nowUtc;
        public long Files;
        public long Bytes;
        private long _lastReportTicks = Environment.TickCount64;
        public readonly ConcurrentBag<string> Skipped = new();

        public void Seen(long size, string currentPath)
        {
            Interlocked.Increment(ref Files);
            Interlocked.Add(ref Bytes, size);
            if (progress is null) return;
            var now = Environment.TickCount64;
            var last = Volatile.Read(ref _lastReportTicks);
            if (now - last < ProgressIntervalMs) return;
            if (Interlocked.CompareExchange(ref _lastReportTicks, now, last) != last) return;
            progress.Report(new ScanProgress(Volatile.Read(ref Files), Volatile.Read(ref Bytes), currentPath));
        }
    }
}
