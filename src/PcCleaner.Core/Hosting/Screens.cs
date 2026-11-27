namespace PcCleaner.Core.Hosting;

/// <summary>Screens a <c>pccleaner:&lt;screen&gt;</c> launch argument may open.</summary>
public static class Screens
{
    public const string History = "gecmis";
    public const string Apps = "uygulamalar";

    public static bool IsAllowed(string? s) => s is History or Apps;
}
