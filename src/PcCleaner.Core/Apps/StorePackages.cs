using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace PcCleaner.Core.Apps;

public sealed record StorePackageInfo(
    string FullName, string FamilyName, string DisplayName, string? Publisher,
    string? Version, string? InstalledLocation, DateTime? InstalledOn);

public interface IStorePackages
{
    /// <summary>Current user's removable Store apps; never throws (error = empty).</summary>
    IReadOnlyList<StorePackageInfo> List();

    /// <summary>On error returns true (counts as installed: the safe direction).</summary>
    bool IsInstalled(string fullName);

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
                        Safe(() => p.InstalledPath), Safe(() => (DateTime?)p.InstalledDate.LocalDateTime)));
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

    public async Task<(bool Ok, string? Error)> RemoveAsync(string fullName, CancellationToken ct)
    {
        try
        {
            var op = new PackageManager().RemovePackageAsync(fullName);
            using var reg = ct.Register(() => op.Cancel());
            var r = await op.AsTask(ct).ConfigureAwait(false);
            return r.ExtendedErrorCode is null || r.ExtendedErrorCode.HResult == 0
                ? (true, null)
                : (false, string.IsNullOrWhiteSpace(r.ErrorText) ? r.ExtendedErrorCode.Message : r.ErrorText);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return (false, ex.Message); }
    }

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
