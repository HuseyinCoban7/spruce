namespace PcCleaner.Core.Scanning;

public interface IDiskScanner
{
    string Name { get; }
    Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct);
}
