namespace PcCleaner.Core;

/// <summary>
/// The name people see (window, message boxes, notifications, Start menu). Internal identifiers keep the old
/// "PcCleaner"/"PC Cleaner" spelling on purpose so updates keep working: the AUMID, the pccleaner: scheme, the data folder
/// %LOCALAPPDATA%\PCCleaner, the exe name, the installer AppId and the scheduled task name.
/// </summary>
public static class Product
{
    public const string Name = "Spruce";
}
