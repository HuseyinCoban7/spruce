namespace PcCleaner.Core.Settings;

public sealed record AppSettings
{
    public List<string> UserProtectedPaths { get; init; } = new();
    public int StaleThresholdMonths { get; init; } = 6;
    public bool ScheduleOfferDismissed { get; init; } = false;
    public bool NotifyGrowth { get; init; } = true;
    public int GrowthThresholdGb { get; init; } = 10;
    public bool NotifyLowSpace { get; init; } = true;
    public int LowSpaceThresholdGb { get; init; } = 50;
    public bool NotifyUnusedApps { get; init; } = true;
}
