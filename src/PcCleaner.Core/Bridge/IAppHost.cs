namespace PcCleaner.Core.Bridge;

/// <summary>Services only the WPF host can provide (elevation, volume info).</summary>
public interface IAppHost
{
    bool IsElevated { get; }
    /// <summary>Elevated, but as another account than the one that asked for the relaunch (its apps are not this account's).</summary>
    bool IsOtherAccount { get; }
    /// <summary>
    /// Whether this copy may be relaunched elevated (spec §2.5 F1): only an install under Program Files, which only
    /// administrators can change. The development build and old per-user installs cannot.
    /// </summary>
    bool CanElevate { get; }
    /// <summary>Relaunches elevated. False when the user cancelled the UAC prompt.</summary>
    bool RestartElevated();
    (long Free, long Total) GetVolumeSpace(string root);
}
