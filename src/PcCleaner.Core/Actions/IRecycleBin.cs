namespace PcCleaner.Core.Actions;

public interface IRecycleBin
{
    /// <summary>Recycle Bin capacity in bytes for the volume holding <paramref name="path"/>; null = could not be read.</summary>
    long? GetMaxCapacityBytes(string path);

    bool TrySend(string path, out string? error);
}
