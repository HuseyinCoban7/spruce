using System.Diagnostics;

namespace PcCleaner.Core.Scanning.Mft;

/// <summary>
/// Builds the disk map by reading the NTFS master file table directly. Needs administrator rights;
/// produces the same <see cref="DirNode"/> model as <see cref="FolderWalkScanner"/>.
/// </summary>
public sealed class MftScanner : IDiskScanner
{
    private const int ChunkBytes = 4 * 1024 * 1024;
    private const long ProgressIntervalMs = 250;

    public string Name => "MFT";

    public Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.Run(() => Scan(rootPath, progress, ct), ct);
    }

    private ScanResult Scan(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var nowUtc = DateTime.UtcNow; // one reference time for every age bucket of this scan
        var full = Path.GetFullPath(rootPath);
        var volumeRoot = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(volumeRoot)) throw new ArgumentException($"Not a local volume path: {rootPath}", nameof(rootPath));

        using var volume = NtfsVolume.Open(volumeRoot);
        var geo = volume.Geometry;
        int capacity = (int)Math.Min(int.MaxValue - 1, geo.MftValidDataLength / Math.Max(1, geo.BytesPerRecord));
        var counter = new ProgressCounter(progress, full);
        var records = counter.Observe(MftRecordStream.Enumerate(volume, geo, ChunkBytes, ct));
        var root = MftTreeBuilder.Build(records, volumeRoot, full, capacity, nowUtc);

        progress?.Report(new ScanProgress(root.FileCount, root.SizeBytes, full));
        sw.Stop();
        return new ScanResult(root, Array.Empty<string>(), sw.Elapsed, Name);
    }

    /// <summary>Counts files while records stream past and reports at most every 250 ms.</summary>
    private sealed class ProgressCounter(IProgress<ScanProgress>? progress, string path)
    {
        private long _files, _bytes, _lastReport = Environment.TickCount64;

        public IEnumerable<MftRecord> Observe(IEnumerable<MftRecord> records)
        {
            foreach (var r in records)
            {
                if (progress is not null && r.InUse && !r.IsDirectory && r.BaseRecordNumber == 0)
                {
                    _files++;
                    _bytes += r.Size;
                    var now = Environment.TickCount64;
                    if (now - _lastReport >= ProgressIntervalMs)
                    {
                        _lastReport = now;
                        progress.Report(new ScanProgress(_files, _bytes, path));
                    }
                }
                yield return r;
            }
        }
    }
}
