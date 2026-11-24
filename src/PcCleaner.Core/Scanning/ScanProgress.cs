namespace PcCleaner.Core.Scanning;

public sealed record ScanProgress(long FilesSeen, long BytesSeen, string CurrentPath);
