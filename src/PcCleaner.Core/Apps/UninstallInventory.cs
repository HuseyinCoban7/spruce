using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace PcCleaner.Core.Apps;

public interface IUninstallInventory
{
    /// <summary>Best effort: an unreadable source or entry is skipped; never throws.</summary>
    IReadOnlyList<UninstallEntry> Read();

    /// <summary>On error returns true (counts as installed: the safe direction).</summary>
    bool Exists(UninstallKeyRef key);
}

/// <summary>
/// Lists the user-visible Uninstall entries of HKLM (64 and WOW6432Node) and HKCU. System components, child
/// entries and updates are hidden.
/// </summary>
public sealed partial class RegistryUninstallInventory : IUninstallInventory
{
    private const string Native = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Wow64 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    private readonly IReadOnlyList<(Func<RegistryKey?> Open, RegistryHive Hive, RegistryView View, string BasePath)> _sources;
    private readonly Func<UninstallKeyRef, bool> _exists;

    public RegistryUninstallInventory() : this(
    [
        (() => Registry.LocalMachine.OpenSubKey(Native), RegistryHive.LocalMachine, RegistryView.Registry64, Native),
        (() => Registry.LocalMachine.OpenSubKey(Wow64), RegistryHive.LocalMachine, RegistryView.Registry64, Wow64),
        (() => Registry.CurrentUser.OpenSubKey(Native), RegistryHive.CurrentUser, RegistryView.Registry64, Native),
    ], RealExists)
    { }

    /// <param name="sources">Openers of the Uninstall keys (null = missing) with the identity used in each entry's key ref. Test seam.</param>
    /// <param name="exists">Existence probe for <see cref="Exists"/>. Test seam.</param>
    internal RegistryUninstallInventory(
        IReadOnlyList<(Func<RegistryKey?> Open, RegistryHive Hive, RegistryView View, string BasePath)> sources,
        Func<UninstallKeyRef, bool> exists)
    {
        _sources = sources;
        _exists = exists;
    }

    public IReadOnlyList<UninstallEntry> Read()
    {
        var result = new List<UninstallEntry>();
        foreach (var src in _sources)
        {
            try
            {
                using var key = src.Open();
                if (key is null) continue;
                foreach (var name in key.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = key.OpenSubKey(name);
                        if (sub is null) continue;
                        var entry = Parse(sub, name, src.Hive, src.View, src.BasePath);
                        if (entry is not null) result.Add(entry);
                    }
                    catch (Exception) { /* unreadable entry: skip */ }
                }
            }
            catch (Exception) { /* unreadable source: skip */ }
        }
        return result;
    }

    public bool Exists(UninstallKeyRef key)
    {
        try { return _exists(key); }
        catch (Exception) { return true; }
    }

    private static bool RealExists(UninstallKeyRef k)
    {
        using var baseKey = RegistryKey.OpenBaseKey(k.Hive, k.View);
        using var sub = baseKey.OpenSubKey(k.SubKeyPath);
        return sub is not null;
    }

    private static UninstallEntry? Parse(RegistryKey sub, string name, RegistryHive hive, RegistryView view, string basePath)
    {
        var display = Str(sub, "DisplayName");
        if (display is null) return null;
        if (Dword(sub, "SystemComponent") == 1) return null;
        if (Str(sub, "ParentKeyName") is not null) return null;
        var release = Str(sub, "ReleaseType");
        if (release is not null && (release.Contains("Update", StringComparison.OrdinalIgnoreCase)
                                    || release.Contains("Hotfix", StringComparison.OrdinalIgnoreCase)))
            return null;

        var uninstall = Str(sub, "UninstallString");
        var msiCode = MsiCode(name, uninstall);
        var isMsi = Dword(sub, "WindowsInstaller") == 1 || (uninstall is not null && MsiExecRegex().IsMatch(uninstall));

        var size = Dword(sub, "EstimatedSize");
        return new UninstallEntry(
            display, Str(sub, "Publisher"), Str(sub, "DisplayVersion"),
            Str(sub, "InstallLocation")?.Trim('"').Trim() is { Length: > 0 } loc ? loc : null,
            ReadInstallDate(sub),
            size is > 0 ? size.Value * 1024L : null,
            uninstall, isMsi, isMsi ? msiCode : null,
            Str(sub, "DisplayIcon"), Dword(sub, "NoRemove") == 1,
            hive == RegistryHive.CurrentUser ? InstallScope.User : InstallScope.Machine,
            new UninstallKeyRef(hive, view, basePath + "\\" + name));
    }

    private static string? Str(RegistryKey k, string value)
    {
        var s = (k.GetValue(value) as string)?.Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }

    private static long? Dword(RegistryKey k, string value) => k.GetValue(value) switch
    {
        int i => (uint)i,
        long l => l,
        _ => null,
    };

    private static DateTime? ReadInstallDate(RegistryKey k)
    {
        var s = Str(k, "InstallDate");
        if (s is not null && DateTime.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return d;
        return LastWrite(k);
    }

    private static string? MsiCode(string keyName, string? uninstall)
    {
        if (GuidRegex().IsMatch(keyName) && keyName.Length == 38) return keyName;
        var m = uninstall is null ? null : GuidInCommandRegex().Match(uninstall);
        return m is { Success: true } ? m.Value : null;
    }

    private static DateTime? LastWrite(RegistryKey k)
    {
        try
        {
            var rc = RegQueryInfoKeyW(k.Handle, nint.Zero, nint.Zero, nint.Zero, nint.Zero, nint.Zero, nint.Zero,
                nint.Zero, nint.Zero, nint.Zero, nint.Zero, out var ft);
            return rc == 0 ? DateTime.FromFileTime(ft).Date : null;
        }
        catch (Exception) { return null; }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegQueryInfoKeyW(SafeRegistryHandle hKey, nint lpClass, nint lpcchClass, nint lpReserved,
        nint lpcSubKeys, nint lpcbMaxSubKeyLen, nint lpcbMaxClassLen, nint lpcValues, nint lpcbMaxValueNameLen,
        nint lpcbMaxValueLen, nint lpcbSecurityDescriptor, out long lpftLastWriteTime);

    [GeneratedRegex(@"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}$")]
    private static partial Regex GuidRegex();

    [GeneratedRegex(@"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}")]
    private static partial Regex GuidInCommandRegex();

    [GeneratedRegex(@"msiexec(\.exe)?""?\s", RegexOptions.IgnoreCase)]
    private static partial Regex MsiExecRegex();
}
