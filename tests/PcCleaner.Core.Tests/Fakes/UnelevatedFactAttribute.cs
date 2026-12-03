using System.Security.Principal;

namespace PcCleaner.Core.Tests.Fakes;

/// <summary>
/// A test that relies on running without elevation: an unelevated token cannot make BUILTIN\Administrators the owner of
/// a new folder, so a create that sets that owner must fail there.
/// </summary>
public sealed class UnelevatedFactAttribute : FactAttribute
{
    public UnelevatedFactAttribute()
    {
        using var id = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator)) Skip = "Runs elevated: Administrators can own the folder";
    }
}
