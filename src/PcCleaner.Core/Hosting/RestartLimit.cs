namespace PcCleaner.Core.Hosting;

/// <summary>
/// At most <paramref name="max"/> uses within <paramref name="window"/>: lets the window reload a crashed page, without
/// reloading forever when the page crashes every time. Not thread-safe (used on the UI thread).
/// </summary>
public sealed class RestartLimit(int max, TimeSpan window, Func<DateTime> clock)
{
    private readonly Queue<DateTime> _uses = new();

    /// <summary>True, and one use counted, while the limit is not reached.</summary>
    public bool TryUse()
    {
        var now = clock();
        while (_uses.TryPeek(out var oldest) && now - oldest > window) _uses.Dequeue();
        if (_uses.Count >= max) return false;
        _uses.Enqueue(now);
        return true;
    }
}
