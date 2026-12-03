namespace PcCleaner.Core.Apps;

/// <summary>How PC Cleaner recognises its own entry in the installed-programs list.</summary>
public static class SelfIdentity
{
    /// <summary>
    /// The Inno Setup uninstall key name: <c>{AppId}_is1</c>. The AppId must match the installer script. The Program Files
    /// install writes it under HKLM (64-bit view); the old per-user install wrote the same name under HKCU. Matched by name
    /// in either hive.
    /// </summary>
    public const string InnoUninstallKeyName = "{6E1B2C47-8D3A-4F59-9A2E-5C7D41B0F3A8}_is1";
}
