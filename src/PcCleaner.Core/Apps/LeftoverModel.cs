using System.Text.RegularExpressions;
using Microsoft.Win32;
using PcCleaner.Core.Safety;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Apps;

/// <summary>Cleaning order (spec §6.8): <see cref="Other"/> first, then <see cref="Registry"/>, then <see cref="Files"/>.</summary>
public enum LeftoverGroup { Files, Registry, Other }

public enum LeftoverKind { Folder, File, RegKey, RegValue, Shortcut, Task, Service }

public enum LeftoverLabel { Certain, Cache, Personal, Suspicious, Protected }

public enum LeftoverReason
{
    InstallFolder, ExactName, PartialName, RoamingSettings, CacheSubfolder, LocalLow, PersonalFolder,
    StoreCache, StoreData, EmptyPublisher, DanglingShortcut, DanglingStartup, DanglingTask, DanglingService,
    /// <summary>An uninstall key without an uninstaller that was merged into the removed program's row (spec §2.2).</summary>
    SiblingEntry,
}

/// <summary>What a leftover row deletes.</summary>
public abstract record LeftoverTarget;

public sealed record FileTarget(string Path) : LeftoverTarget;

public sealed record RegKeyTarget(RegistryHive Hive, RegistryView View, string KeyPath) : LeftoverTarget;

public sealed record RegValueTarget(StartupValueRef Value) : LeftoverTarget;

public sealed record TaskTarget(TaskRef Task) : LeftoverTarget;

public sealed record ServiceTarget(ServiceRef Service) : LeftoverTarget;

/// <summary>
/// One thing an uninstalled program left behind.
/// <para><see cref="Waiver"/>: <see cref="ProtectionWaiver.IdeConfig"/> for a folder only the IDE settings rules protect,
/// <see cref="ProtectionWaiver.StartMenuEntry"/> for a snapshot shortcut or a Start Menu folder it leaves empty; otherwise None.</para>
/// <para><see cref="IsPersonalFolder"/>: lies in a personal folder (Documents, Desktop, …), recycling it needs the extra confirmation.</para>
/// <para><see cref="Note"/>: the protection rule's name, the still-installed program's name, or "running" (a service).</para>
/// </summary>
public sealed record LeftoverItem(
    string Id, LeftoverGroup Group, LeftoverKind Kind, string Name, string Location, long? SizeBytes,
    LeftoverLabel Label, LeftoverReason Reason, bool Selectable, bool DefaultSelected, bool RequiresAdmin, bool IsPersonalFolder,
    ProtectionWaiver Waiver, string? Note, LeftoverTarget Target);

/// <summary>
/// Programs still installed after a removal, for shared-folder checks. <see cref="Complete"/> is false when the registry
/// inventory could not be read (R53): then another program claiming a leftover's name cannot be ruled out.
/// </summary>
public sealed record RemainingPrograms(IReadOnlyList<InstalledProgram> Programs, bool Complete);

/// <summary>
/// The rule for an uninstall key merged into a removed program's row (spec §2.2), checked by the scanner and again by the
/// cleaner: the snapshot names it, it is one entry directly under an HKLM / HKCU Uninstall key, and right now it still shows
/// the sibling's name and has no uninstaller.
/// </summary>
internal static partial class SiblingKeys
{
    /// <summary>The snapshot's sibling for this key when the key is such a leftover now; otherwise null.</summary>
    public static SiblingInfo? Leftover(IReadOnlyList<SiblingInfo>? siblings, RegistryHive hive, RegistryView view, string? keyPath,
        IRegistryAccess registry)
    {
        if (hive is not (RegistryHive.LocalMachine or RegistryHive.CurrentUser) || view is not (RegistryView.Registry64 or RegistryView.Registry32)
            || keyPath is null || EntryPath().Match(keyPath) is not { Success: true } m || m.Groups[1].Value.Trim() is "" or "." or "..")
            return null;
        var sibling = (siblings ?? []).FirstOrDefault(s => s is { Kind: AppKind.Classic, Key: { } k } && k.Hive == hive && k.View == view
            && string.Equals(k.SubKeyPath, keyPath, StringComparison.OrdinalIgnoreCase));
        if (sibling is null || string.IsNullOrWhiteSpace(sibling.Name) || !registry.KeyExists(hive, view, keyPath)) return null;
        if (registry.ReadValue(hive, view, keyPath, "DisplayName")?.Value is not string name || name.Trim() != sibling.Name.Trim()) return null;
        // Any uninstaller keeps it a program of its own.
        var uninstall = registry.ReadValue(hive, view, keyPath, "UninstallString");
        return uninstall is null || uninstall.Value.Value is string s && string.IsNullOrWhiteSpace(s) ? sibling : null;
    }

    [GeneratedRegex(@"^SOFTWARE\\(?:WOW6432Node\\)?Microsoft\\Windows\\CurrentVersion\\Uninstall\\([^\\]+)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EntryPath();
}
