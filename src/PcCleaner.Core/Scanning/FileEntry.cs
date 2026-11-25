namespace PcCleaner.Core.Scanning;

public sealed record FileEntry(string Name, string FullPath, long SizeBytes)
{
    public DateTime LastUsedUtc { get; init; }
}
