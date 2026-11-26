namespace PcCleaner.Core.Safety;

/// <summary>
/// A narrow, caller-chosen exception to the protection rules (see <see cref="ProtectionService.CheckWaiving"/>).
/// <see cref="None"/> is the normal, full protection.
/// </summary>
public enum ProtectionWaiver
{
    None,
    /// <summary>Ignore only the IDE settings rules (JetBrains, VS Code user data, .vscode). Keys and git/npm/maven config stay protected.</summary>
    IdeConfig,
    /// <summary>
    /// A <c>.lnk</c> file or folder strictly under a Start Menu <c>Programs</c> folder may be recycled: ignores only the System rules
    /// rooted exactly at <c>%APPDATA%\Microsoft\Windows</c> and <c>%ProgramData%\Microsoft</c>.
    /// </summary>
    StartMenuEntry,
}
