namespace PcCleaner.Core.Safety;

/// <summary>Personal folders: items in them are personal data (extra confirmation). SavedGames holds game saves.</summary>
public enum KnownFolder { Documents, Desktop, Pictures, Videos, Music, Downloads, SavedGames }

public interface IEnvironmentInfo
{
    string UserProfile { get; }
    string LocalAppData { get; }
    string RoamingAppData { get; }
    string WindowsDir { get; }
    string? OneDriveDir { get; }
    /// <summary>E.g. <c>C:\</c>.</summary>
    string SystemDrive { get; }
    string ProgramData { get; }
    string ProgramFiles { get; }
    string? ProgramFilesX86 { get; }
    string PublicDir { get; }
    /// <summary>Machine + User variables merged (PATH is Machine;User).</summary>
    IReadOnlyDictionary<string, string> EnvironmentVariables { get; }
    IReadOnlyDictionary<KnownFolder, string> KnownFolders { get; }
    IReadOnlyList<string> DevToolInstallDirs { get; }
}
