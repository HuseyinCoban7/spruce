using Microsoft.Win32;

namespace PcCleaner.Core.Apps;

public enum InstallScope { User, Machine }

public enum AppKind { Classic, Store }

/// <summary>SubKeyPath e.g. SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Discord</summary>
public sealed record UninstallKeyRef(RegistryHive Hive, RegistryView View, string SubKeyPath);

public sealed record UninstallEntry(
    string DisplayName, string? Publisher, string? DisplayVersion, string? InstallLocation,
    DateTime? InstallDate, long? EstimatedSizeBytes, string? UninstallString, bool IsMsi, string? MsiProductCode,
    string? DisplayIcon, bool NoRemove, InstallScope Scope, UninstallKeyRef Key);
