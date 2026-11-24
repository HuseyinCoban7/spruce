namespace PcCleaner.Core.Scanning;

/// <param name="FallbackReason">Why the fast scanner failed when a fallback scanner produced this result; null otherwise.</param>
public sealed record ScanResult(DirNode Root, IReadOnlyList<string> SkippedPaths, TimeSpan Elapsed, string ScannerName,
                                string? FallbackReason = null);
