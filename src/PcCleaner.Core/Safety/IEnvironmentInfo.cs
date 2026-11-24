namespace PcCleaner.Core.Safety;

public enum KnownFolder { Documents, Desktop, Pictures, Videos, Music, Downloads }

public interface IEnvironmentInfo
{
    string UserProfile { get; }
    string LocalAppData { get; }
    string RoamingAppData { get; }
    string WindowsDir { get; }
    string? OneDriveDir { get; }
    /// <summary>Machine + User variables merged (PATH is Machine;User).</summary>
    IReadOnlyDictionary<string, string> EnvironmentVariables { get; }
    IReadOnlyDictionary<KnownFolder, string> KnownFolders { get; }
    IReadOnlyList<string> DevToolInstallDirs { get; }
}
