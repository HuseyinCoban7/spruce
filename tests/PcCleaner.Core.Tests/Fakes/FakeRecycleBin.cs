using PcCleaner.Core.Actions;

namespace PcCleaner.Core.Tests.Fakes;

public sealed class FakeRecycleBin : IRecycleBin
{
    public long? Capacity { get; init; } = long.MaxValue;
    public string? FailWith { get; init; }
    public List<string> Sent { get; } = new();

    public long? GetMaxCapacityBytes(string path) => Capacity;

    public bool TrySend(string path, out string? error)
    {
        if (FailWith is not null) { error = FailWith; return false; }
        Sent.Add(path);
        error = null;
        return true;
    }
}
