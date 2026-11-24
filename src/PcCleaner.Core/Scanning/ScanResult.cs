namespace PcCleaner.Core.Scanning;

public sealed record ScanResult(DirNode Root, IReadOnlyList<string> SkippedPaths, TimeSpan Elapsed, string ScannerName);
