using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Tests.Fakes;

public sealed class FakeEnvironmentInfo : IEnvironmentInfo
{
    public string UserProfile { get; init; } = @"C:\Users\u";
    public string LocalAppData { get; init; } = @"C:\Users\u\AppData\Local";
    public string RoamingAppData { get; init; } = @"C:\Users\u\AppData\Roaming";
    public string WindowsDir { get; init; } = @"C:\Windows";
    public string? OneDriveDir { get; init; }
    public string SystemDrive { get; init; } = @"C:\";
    public string ProgramData { get; init; } = @"C:\ProgramData";
    public string ProgramFiles { get; init; } = @"C:\Program Files";
    public string? ProgramFilesX86 { get; init; } = @"C:\Program Files (x86)";
    public string PublicDir { get; init; } = @"C:\Users\Public";
    public IReadOnlyDictionary<string, string> EnvironmentVariables { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<KnownFolder, string> KnownFolders { get; init; } =
        Enum.GetValues<KnownFolder>().ToDictionary(k => k, k => $@"C:\Users\u\{FolderName(k)}");

    /// <summary>The folder's usual name on disk (enum names have no spaces).</summary>
    public static string FolderName(KnownFolder k) => k == KnownFolder.SavedGames ? "Saved Games" : k.ToString();
    public IReadOnlyList<string> DevToolInstallDirs { get; init; } = [];
}
