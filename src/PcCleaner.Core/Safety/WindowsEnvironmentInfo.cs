using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PcCleaner.Core.Safety;

public sealed class WindowsEnvironmentInfo : IEnvironmentInfo
{
    private static readonly string[] UninstallKeys =
    [
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
    ];

    public WindowsEnvironmentInfo()
    {
        UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        RoamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var sd = Environment.GetEnvironmentVariable("SystemDrive");
        SystemDrive = !string.IsNullOrWhiteSpace(sd) && sd.Length >= 2 && sd[1] == ':'
            ? sd[..2] + "\\"
            : Path.GetPathRoot(WindowsDir) ?? @"C:\";
        ProgramData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        ProgramFilesX86 = string.IsNullOrWhiteSpace(pf86) ? null : pf86;
        var pub = Environment.GetEnvironmentVariable("PUBLIC");
        PublicDir = string.IsNullOrWhiteSpace(pub) ? Path.Combine(SystemDrive, "Users", "Public") : pub;
        EnvironmentVariables = ReadEnvironmentVariables();
        EnvironmentVariables.TryGetValue("OneDrive", out var od);
        OneDriveDir = string.IsNullOrWhiteSpace(od) ? Environment.GetEnvironmentVariable("OneDrive") : od;
        if (string.IsNullOrWhiteSpace(OneDriveDir)) OneDriveDir = null;
        KnownFolders = ReadKnownFolders();
        DevToolInstallDirs = ReadDevToolDirs();
    }

    public string UserProfile { get; }
    public string LocalAppData { get; }
    public string RoamingAppData { get; }
    public string WindowsDir { get; }
    public string? OneDriveDir { get; }
    public string SystemDrive { get; }
    public string ProgramData { get; }
    public string ProgramFiles { get; }
    public string? ProgramFilesX86 { get; }
    public string PublicDir { get; }
    public IReadOnlyDictionary<string, string> EnvironmentVariables { get; }
    public IReadOnlyDictionary<KnownFolder, string> KnownFolders { get; }
    public IReadOnlyList<string> DevToolInstallDirs { get; }

    private static Dictionary<string, string> ReadEnvironmentVariables()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var machine = Read(EnvironmentVariableTarget.Machine);
        var user = Read(EnvironmentVariableTarget.User);
        foreach (var (k, v) in machine) result[k] = v;
        foreach (var (k, v) in user) result[k] = v;
        machine.TryGetValue("PATH", out var mp);
        user.TryGetValue("PATH", out var up);
        var path = string.Join(';', new[] { mp, up }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (path.Length > 0) result["PATH"] = path;
        return result;

        static Dictionary<string, string> Read(EnvironmentVariableTarget t)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables(t))
                    if (e.Key is string k && e.Value is string v) d[k] = v;
            }
            catch (Exception) { /* unreadable scope: treat as empty */ }
            return d;
        }
    }

    private static readonly (KnownFolder Folder, Guid Id)[] FolderIds =
    [
        (KnownFolder.Documents, new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7")),
        (KnownFolder.Desktop, new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641")),
        (KnownFolder.Pictures, new Guid("33E28130-4E1E-4676-835A-98395C3BC3BB")),
        (KnownFolder.Videos, new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC")),
        (KnownFolder.Music, new Guid("4BD8D571-6D19-48D3-BE97-422220080E43")),
        (KnownFolder.Downloads, new Guid("374DE290-123F-4565-9164-39C4925E467B")),
    ];

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    private static Dictionary<KnownFolder, string> ReadKnownFolders()
    {
        var d = new Dictionary<KnownFolder, string>();
        foreach (var (folder, id) in FolderIds)
        {
            var guid = id;
            IntPtr ptr = IntPtr.Zero;
            try
            {
                if (SHGetKnownFolderPath(ref guid, 0, IntPtr.Zero, out ptr) == 0 && Marshal.PtrToStringUni(ptr) is { Length: > 0 } p)
                    d[folder] = p;
            }
            catch (Exception) { /* skip unavailable folder */ }
            finally { if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr); }
        }
        return d;
    }

    private static List<string> ReadDevToolDirs()
    {
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Scan(RegistryKey? root, string subPath)
        {
            try
            {
                using var key = root?.OpenSubKey(subPath);
                if (key is null) return;
                foreach (var name in key.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = key.OpenSubKey(name);
                        if (sub is null) continue;
                        // Per-value GetValue + as-string: some subkeys hold odd value kinds; one bad entry must not break the list.
                        var display = sub.GetValue("DisplayName") as string;
                        var location = (sub.GetValue("InstallLocation") as string)?.Trim().Trim('"');
                        if (string.IsNullOrWhiteSpace(display) || string.IsNullOrWhiteSpace(location)) continue;
                        if (!DevToolMatcher.IsDevTool(display)) continue;
                        if (seen.Add(location)) dirs.Add(location);
                    }
                    catch (Exception) { /* skip bad subkey */ }
                }
            }
            catch (Exception) { /* skip unreadable root */ }
        }

        foreach (var k in UninstallKeys) Scan(Registry.LocalMachine, k);
        Scan(Registry.CurrentUser, UninstallKeys[0]);
        return dirs;
    }
}
