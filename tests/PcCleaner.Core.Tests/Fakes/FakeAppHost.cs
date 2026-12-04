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
    /// <summary>What <see cref="ElevatedEnvironmentBlock"/> answers: a harmless block by default, never the real one.</summary>
    public string? EnvironmentBlock { get; set; } = "Path=C:\\Windows\0\0";
    public int EnvironmentBlockReads { get; private set; }
    public string? ElevatedEnvironmentBlock() { EnvironmentBlockReads++; return EnvironmentBlock; }
    /// <summary>What <see cref="ConfirmAdminAction"/> answers; by default a yes to everything (the page's flags then decide).</summary>
    public Func<AdminConsentRequest, AdminConsentAnswer?> Consent { get; set; } = _ => new AdminConsentAnswer(true, true);
    private readonly List<AdminConsentRequest> _consentRequests = [];
    public IReadOnlyList<AdminConsentRequest> ConsentRequests { get { lock (_consentRequests) return _consentRequests.ToList(); } }
    public AdminConsentAnswer? ConfirmAdminAction(AdminConsentRequest request)
    {
        lock (_consentRequests) _consentRequests.Add(request);
        return Consent(request);
    }
    public bool ThrowOnVolume { get; init; }
    /// <summary>When set, <see cref="GetVolumeSpace"/> blocks until it is signalled.</summary>
    public ManualResetEventSlim? VolumeGate { get; init; }
    public (long Free, long Total) GetVolumeSpace(string root)
    {
        VolumeGate?.Wait();
        return ThrowOnVolume ? throw new InvalidOperationException("volume boom") : (1_000, 5_000);
    }
}
