using PcCleaner.Core.Safety;
using PcCleaner.Core.Settings;
using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Tests.Fakes;

/// <summary>
/// A <see cref="TempTree"/> laid out like a machine for the cache roots: <c>temp</c> (the Temp path), <c>profile</c>
/// (UserProfile), <c>local</c> (LocalAppData) and <c>win</c> (WindowsDir). Nothing outside the tree is ever touched.
/// </summary>
public sealed class CacheSandbox : IDisposable
{
    public TempTree Tree { get; } = new();
    public string TempDir => Path.Combine(Tree.Root, "temp");
    public string Profile => Path.Combine(Tree.Root, "profile");
    public string Local => Path.Combine(Tree.Root, "local");
    public string WinDir => Path.Combine(Tree.Root, "win");
    public FakeEnvironmentInfo Env { get; }

    public CacheSandbox()
    {
        Env = new FakeEnvironmentInfo
        {
            UserProfile = Profile,
            LocalAppData = Local,
            RoamingAppData = Path.Combine(Profile, "AppData", "Roaming"),
            WindowsDir = WinDir,
        };
    }

    /// <summary>Project-marker checks above tool-reported roots stay inside the sandbox (the machine's own folders may be repositories).</summary>
    public CacheLocations Locations(Func<string, string?>? runTool = null, bool isElevated = false) =>
        new(Env, runTool ?? (_ => null), TempDir, isElevated) { MarkerFloor = Tree.Root };

    /// <summary>
    /// Protection rules of a default (fake <c>C:\Users\u</c>) machine, which say nothing about the sandbox, plus the
    /// given user-protected paths.
    /// </summary>
    public ProtectionService Protection(params string[] userPaths)
    {
        var store = new SettingsStore(Path.Combine(Tree.Root, "settings-" + Guid.NewGuid().ToString("N") + ".json"));
        var p = new ProtectionService(new FakeEnvironmentInfo(), store);
        foreach (var u in userPaths) p.AddUserPath(u);
        return p;
    }

    public string Dir(string relPath, DateTime? lastWriteUtc = null)
    {
        var full = Path.Combine(Tree.Root, relPath);
        Directory.CreateDirectory(full);
        if (lastWriteUtc is { } w) Directory.SetLastWriteTimeUtc(full, w);
        return full;
    }

    /// <summary>Sets a directory's last-write time (call after its contents are created: creating files bumps it).</summary>
    public void Age(string relPath, DateTime lastWriteUtc) => Directory.SetLastWriteTimeUtc(Path.Combine(Tree.Root, relPath), lastWriteUtc);

    public string File(string relPath, long size, DateTime lastUsedUtc) => Tree.File(relPath, size, lastUsedUtc, lastUsedUtc);

    public void Dispose() => Tree.Dispose();
}
