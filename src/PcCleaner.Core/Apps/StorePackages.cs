using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace PcCleaner.Core.Apps;

/// <param name="IsDeveloperSigned">
/// Signed by its developer rather than the Store: sideloaded or an identity package a classic program registers for itself
/// (e.g. its Explorer context-menu extension).
/// </param>
/// <param name="ExternalLocation">
/// For a sparse package, the folder of the program it gives an identity to (its files live there, not under WindowsApps);
/// otherwise null.
/// </param>
public sealed record StorePackageInfo(
    string FullName, string FamilyName, string DisplayName, string? Publisher,
    string? Version, string? InstalledLocation, DateTime? InstalledOn, bool IsDeveloperSigned = false,
    string? ExternalLocation = null);

public interface IStorePackages
{
    /// <summary>Current user's removable Store apps; never throws (error = empty).</summary>
    IReadOnlyList<StorePackageInfo> List();

    /// <summary>On error returns true (counts as installed: the safe direction).</summary>
    bool IsInstalled(string fullName);

    /// <summary>
    /// True when any package of the family (any version or architecture) is installed for the current user. On error
    /// returns true (counts as installed: the safe direction).
    /// </summary>
    bool IsFamilyInstalled(string familyName);

    Task<(bool Ok, string? Error)> RemoveAsync(string fullName, CancellationToken ct);
}

public sealed class WinRtStorePackages : IStorePackages
{
    public IReadOnlyList<StorePackageInfo> List()
    {
        var result = new List<StorePackageInfo>();
        try
        {
            foreach (var p in new PackageManager().FindPackagesForUser(""))
            {
                try
                {
                    if (p.IsFramework || p.IsResourcePackage || p.SignatureKind == PackageSignatureKind.System) continue;
                    var name = DisplayNameOf(p);
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var v = p.Id.Version;
                    result.Add(new StorePackageInfo(
                        p.Id.FullName, p.Id.FamilyName, name, Safe(() => p.PublisherDisplayName),
                        $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}",
                        Safe(() => p.InstalledPath), Safe(() => (DateTime?)p.InstalledDate.LocalDateTime),
                        DeveloperSigned(() => p.SignatureKind), ExternalPath(() => p.EffectiveExternalPath)));
                }
                catch (Exception) { /* unreadable package: skip */ }
            }
        }
        catch (Exception) { return []; }
        return result;
    }

    public bool IsInstalled(string fullName)
    {
        try { return new PackageManager().FindPackageForUser("", fullName) is not null; }
        catch (Exception) { return true; }
    }

    public bool IsFamilyInstalled(string familyName)
    {
        if (string.IsNullOrWhiteSpace(familyName)) return true;
        try { return new PackageManager().FindPackagesForUser("", familyName).Any(); }
        catch (Exception) { return true; }
    }

    /// <summary>
    /// Waits for a running deployment operation. <paramref name="stopWaiting"/> ends only the wait (with an
    /// <see cref="OperationCanceledException"/>); the operation itself is never cancelled and runs to its end.
    /// </summary>
    internal static Task<T> WaitOnly<T>(Task<T> operation, CancellationToken stopWaiting) => operation.WaitAsync(stopWaiting);

    public async Task<(bool Ok, string? Error)> RemoveAsync(string fullName, CancellationToken ct)
    {
        try
        {
            // "Stop waiting" ends only the wait: a removal cancelled half-way could leave the package broken.
            var r = await WaitOnly(new PackageManager().RemovePackageAsync(fullName).AsTask(), ct).ConfigureAwait(false);
            return r.ExtendedErrorCode is null || r.ExtendedErrorCode.HResult == 0
                ? (true, null)
                : (false, string.IsNullOrWhiteSpace(r.ErrorText) ? r.ExtendedErrorCode.Message : r.ErrorText);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return (false, ex.Message); }
    }

    /// <summary>True only for a readable Developer signature: an unreadable package is never merged into another row.</summary>
    internal static bool DeveloperSigned(Func<PackageSignatureKind> signatureKind) =>
        Safe(() => signatureKind() == PackageSignatureKind.Developer);

    /// <summary>The sparse package's external folder; null when there is none or it cannot be read (or the API is missing).</summary>
    internal static string? ExternalPath(Func<string?> read) => Safe(read) is { } path && !string.IsNullOrWhiteSpace(path) ? path : null;

    private static string DisplayNameOf(Package p)
    {
        var n = Safe(() => p.DisplayName);
        return string.IsNullOrWhiteSpace(n) || n.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) ? p.Id.Name : n;
    }

    private static T? Safe<T>(Func<T> f)
    {
        try { return f(); }
        catch (Exception) { return default; }
    }
}
