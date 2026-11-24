using System.Diagnostics;

namespace PcCleaner.Core.Scanning;

/// <summary>
/// Runs <see cref="Primary"/>; if it fails for any reason other than cancellation, runs the fallback
/// scanner instead and reports its result under <c>fallbackName</c>, with the failure in
/// <see cref="ScanResult.FallbackReason"/>.
/// </summary>
public sealed class FallbackScanner(IDiskScanner primary, IDiskScanner fallback, string fallbackName) : IDiskScanner
{
    private const int MaxReasonLength = 200;

    public IDiskScanner Primary => primary;

    public string Name => primary.Name;

    /// <summary>Raised with a short reason when the primary scanner failed and the fallback is about to start.</summary>
    public event Action<string>? FallbackStarted;

    public async Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        string reason;
        try
        {
            return await primary.ScanAsync(rootPath, progress, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Debug.WriteLine($"{primary.Name} scan failed, falling back: {e}");
            reason = Shorten(e.Message);
        }
        FallbackStarted?.Invoke(reason);
        var result = await fallback.ScanAsync(rootPath, progress, ct).ConfigureAwait(false);
        return result with { ScannerName = fallbackName, FallbackReason = reason };
    }

    private static string Shorten(string message)
    {
        var s = string.IsNullOrWhiteSpace(message) ? "unknown error" : message.Trim();
        return s.Length <= MaxReasonLength ? s : s[..(MaxReasonLength - 1)] + "…";
    }
}
