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
    /// <summary>
    /// The environment block an elevated relaunch of this copy would get (<c>name=value\0…\0\0</c>): built from the
    /// registry for this account, user-writable <c>HKCU\Environment</c> included, nothing inherited from this process
    /// (R34). Null when it cannot be built. Judged by <see cref="Hosting.ElevatedEnvironment.CheckElevation"/>.
    /// </summary>
    string? ElevatedEnvironmentBlock();
    /// <summary>
    /// Relaunches elevated. False when the user cancelled the UAC prompt, or when this copy is not installed or the
    /// environment the elevated copy would get is unsafe (checked again right before the start).
    /// </summary>
    bool RestartElevated();
    (long Free, long Total) GetVolumeSpace(string root);
    /// <summary>
    /// Asks the user, in a window of this (elevated) process, to confirm <paramref name="request"/>. The WebView2 browser
    /// runs de-elevated, so any program of the same user could drive the page: only this window, which such programs
    /// cannot click or type into (UIPI), may say yes. Null: refused (or the window could not be shown). Called only
    /// while elevated, from a worker thread; blocks until the user answers.
    /// </summary>
    AdminConsentAnswer? ConfirmAdminAction(AdminConsentRequest request);
}
