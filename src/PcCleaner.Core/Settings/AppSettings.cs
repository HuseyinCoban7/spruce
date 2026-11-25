namespace PcCleaner.Core.Settings;

public sealed record AppSettings
{
    public List<string> UserProtectedPaths { get; init; } = new();
    public int StaleThresholdMonths { get; init; } = 6;
}
