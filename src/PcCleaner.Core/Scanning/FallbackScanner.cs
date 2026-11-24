using System.Diagnostics;

namespace PcCleaner.Core.Scanning;

/// <summary>
/// Runs <see cref="Primary"/>; if it fails for any reason other than cancellation, runs the fallback
/// scanner instead and reports its result under <c>fallbackName</c>.
/// </summary>
public sealed class FallbackScanner(IDiskScanner primary, IDiskScanner fallback, string fallbackName) : IDiskScanner
{
    public IDiskScanner Primary => primary;

    public string Name => primary.Name;

    public async Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        try
        {
            return await primary.ScanAsync(rootPath, progress, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Debug.WriteLine($"{primary.Name} scan failed, falling back: {e}");
        }
        var result = await fallback.ScanAsync(rootPath, progress, ct).ConfigureAwait(false);
        return result with { ScannerName = fallbackName };
    }
}
