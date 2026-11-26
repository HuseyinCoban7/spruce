using PcCleaner.Core.Bridge;

namespace PcCleaner.Core.Tests.Fakes;

public sealed class FakeAppHost : IAppHost
{
    public bool IsElevated { get; init; } = true;
    public bool IsOtherAccount { get; init; }
    public bool RestartResult { get; init; } = true;
    public int RestartCalls { get; private set; }
    public bool RestartElevated() { RestartCalls++; return RestartResult; }
    public bool ThrowOnVolume { get; init; }
    public (long Free, long Total) GetVolumeSpace(string root) =>
        ThrowOnVolume ? throw new InvalidOperationException("volume boom") : (1_000, 5_000);
}
