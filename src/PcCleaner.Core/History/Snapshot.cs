namespace PcCleaner.Core.History;

public enum SnapshotKind { Manual, Scheduled }

public enum ScannerFamily { Mft, FolderWalk }

public static class ScannerFamilies
{
    public static ScannerFamily Of(string scannerName) =>
        scannerName == "MFT" ? ScannerFamily.Mft : ScannerFamily.FolderWalk;
}

public record FolderSize(string Path, long Bytes);

public record ProgramUsage(string Key, string Name, DateTime? LastUsedUtc);

/// <summary>One disk scan. <paramref name="Programs"/> null means "unknown".</summary>
public record Snapshot(
    DateTime TakenUtc,
    string Volume,
    long UsedBytes,
    long TotalBytes,
    long ScannedBytes,
    string ScannerName,
    SnapshotKind Kind,
    bool Elevated,
    IReadOnlyList<FolderSize> Folders,
    IReadOnlyList<string> SkippedPaths,
    IReadOnlyList<ProgramUsage>? Programs);

public record SnapshotHeader(
    long Id,
    DateTime TakenUtc,
    long UsedBytes,
    long TotalBytes,
    string ScannerName,
    SnapshotKind Kind,
    bool Elevated)
{
    public ScannerFamily Family => ScannerFamilies.Of(ScannerName);
    public long FreeBytes => TotalBytes - UsedBytes;
}

/// <summary>Folder sizes keyed case-insensitively.</summary>
public record SnapshotData(IReadOnlyDictionary<string, long> Folders, IReadOnlyList<string> SkippedPaths);
