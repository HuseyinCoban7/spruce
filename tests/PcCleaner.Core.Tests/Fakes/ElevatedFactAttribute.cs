using System.Security.Principal;

namespace PcCleaner.Core.Tests.Fakes;

public static class Elevation
{
    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
}

/// <summary>Runs only in an elevated (administrator) test process.</summary>
public sealed class ElevatedFactAttribute : FactAttribute
{
    public ElevatedFactAttribute()
    {
        if (!Elevation.IsElevated) Skip = "Requires elevation";
    }
}

/// <summary>Runs only in a non-elevated test process.</summary>
public sealed class NotElevatedFactAttribute : FactAttribute
{
    public NotElevatedFactAttribute()
    {
        if (Elevation.IsElevated) Skip = "Requires a non-elevated process";
    }
}
