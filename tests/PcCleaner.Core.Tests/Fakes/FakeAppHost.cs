using PcCleaner.Core.Bridge;

namespace PcCleaner.Core.Tests.Fakes;

public sealed class FakeAppHost : IAppHost
{
    public bool IsElevated { get; init; } = true;
    public bool IsOtherAccount { get; init; }
    public bool CanElevate { get; init; } = true;
    public bool RestartResult { get; init; } = true;
    public int RestartCalls { get; private set; }
    public bool RestartElevated() { RestartCalls++; return RestartResult; }
    public bool ThrowOnVolume { get; init; }
    /// <summary>When set, <see cref="GetVolumeSpace"/> blocks until it is signalled.</summary>
    public ManualResetEventSlim? VolumeGate { get; init; }
    public (long Free, long Total) GetVolumeSpace(string root)
    {
        VolumeGate?.Wait();
        return ThrowOnVolume ? throw new InvalidOperationException("volume boom") : (1_000, 5_000);
    }
}
