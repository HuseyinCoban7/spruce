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
