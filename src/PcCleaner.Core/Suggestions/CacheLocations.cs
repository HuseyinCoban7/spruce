using System.Diagnostics;
using System.Text;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Suggestions;

/// <summary>An allow-listed cache / temp folder. Only entries strictly below <see cref="Path"/> are ever deleted.</summary>
public sealed record CacheRoot(ReasonCode Reason, string Path, bool RequiresAdmin);

/// <summary>
/// The cache and temp roots of this machine. Missing roots, roots that are reparse points and roots that would cover
/// a drive, a user / system base folder or a known folder are left out.
/// </summary>
public sealed class CacheLocations
{
    private const string NpmCommand = "npm config get cache";
    private const string PipCommand = "pip cache dir";

    /// <summary>The only commands <see cref="RunTool(string)"/> runs: command → (executable on PATH, arguments).</summary>
    private static readonly Dictionary<string, (string Exe, string[] Args)> KnownTools = new(StringComparer.Ordinal)
    {
        [NpmCommand] = ("npm.cmd", ["config", "get", "cache"]),
        [PipCommand] = ("pip.exe", ["cache", "dir"]),
    };

    private readonly IEnvironmentInfo _env;
    private readonly string? _tempPath;
    private readonly Lazy<string?> _npmTool;
    private readonly Lazy<string?> _pipTool;
    private readonly string[] _baseFolders;
    private readonly BroadMarkerRoots _broadRoots;
    private readonly bool _elevated;

    /// <param name="isElevated">
    /// Defaults to <see cref="Environment.IsPrivilegedProcess"/>. An elevated process never runs npm / pip (a user-writable
    /// tool on PATH must not run as administrator); the default cache paths are used instead.
    /// </param>
    public CacheLocations(IEnvironmentInfo env, Func<string, string?> runTool, string? tempPath = null, bool? isElevated = null)
    {
        _env = env;
        _broadRoots = new BroadMarkerRoots(env);
        _tempPath = tempPath ?? Path.GetTempPath();
        var elevated = _elevated = isElevated ?? Environment.IsPrivilegedProcess;
        _npmTool = new Lazy<string?>(() => elevated ? null : SafeRun(runTool, NpmCommand));
        _pipTool = new Lazy<string?>(() => elevated ? null : SafeRun(runTool, PipCommand));

        // A root may lie below these folders but never be one of them or above them.
        _baseFolders = new[]
            {
                env.UserProfile, env.LocalAppData, env.RoamingAppData, env.WindowsDir, env.ProgramData, env.ProgramFiles,
                env.ProgramFilesX86, env.PublicDir, env.OneDriveDir,
                string.IsNullOrWhiteSpace(env.SystemDrive) ? null : System.IO.Path.Combine(env.SystemDrive, "Users"),
            }
            .Concat(env.KnownFolders.Values)
            .Select(Absolute).OfType<string>()
            .Select(b => LongForm(b) ?? b)
            .ToArray();

        WindowsTempPath = string.IsNullOrWhiteSpace(env.WindowsDir) ? null
            : LongForm(Absolute(System.IO.Path.Combine(env.WindowsDir, "Temp")));
    }

    /// <summary>Whether this process is elevated (as given at construction).</summary>
    internal bool IsElevated => _elevated;

    /// <summary><c>&lt;WindowsDir&gt;\Temp</c> in normalized long form (from the environment, never from a caller), or null.</summary>
    public string? WindowsTempPath { get; }

    /// <summary>
    /// True only for a <see cref="ReasonCode.WindowsTemp"/> root whose path is exactly <see cref="WindowsTempPath"/>:
    /// the one root the Windows Temp protection carve-out (<see cref="ProtectionService.CheckInWindowsTemp"/>) is for.
    /// </summary>
    public bool IsWindowsTempRoot(CacheRoot root)
    {
        if (root is null || root.Reason != ReasonCode.WindowsTemp || WindowsTempPath is null) return false;
        var p = Absolute(root.Path);
        return p is not null && p.Equals(WindowsTempPath, StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<CacheRoot> Roots()
    {
        var roots = new List<CacheRoot>();
        void Add(ReasonCode reason, string? path, bool requiresAdmin = false)
        {
            var p = LongForm(Absolute(path));
            if (p is not null && IsUsableRoot(p)) roots.Add(new CacheRoot(reason, p, requiresAdmin));
        }
        string? Under(string? parent, string rel) => string.IsNullOrWhiteSpace(parent) ? null : System.IO.Path.Combine(parent, rel);

        Add(ReasonCode.TempOld, _tempPath);
        Add(ReasonCode.WindowsTemp, WindowsTempPath, requiresAdmin: true);
        Add(ReasonCode.NpmCache, ToolRoot(_npmTool.Value) ?? Under(_env.LocalAppData, "npm-cache"));
        Add(ReasonCode.PipCache, ToolRoot(_pipTool.Value) ?? Under(_env.LocalAppData, @"pip\Cache"));
        Add(ReasonCode.GradleDistUnused, Under(_env.UserProfile, @".gradle\wrapper\dists"));
        Add(ReasonCode.GradleCacheUnused, Under(_env.UserProfile, @".gradle\caches\modules-2"));
        Add(ReasonCode.MavenUnused, Under(_env.UserProfile, @".m2\repository"));
        return roots;
    }

    /// <summary>
    /// True when <paramref name="root"/> is one of <see cref="Roots"/> (same reason and path). The Windows Temp root is
    /// allow-listed only in an elevated process (R23): without elevation it is shown, never cleaned.
    /// </summary>
    public bool IsAllowListed(CacheRoot root)
    {
        if (root is null) return false;
        if (root.Reason == ReasonCode.WindowsTemp && (!_elevated || !IsWindowsTempRoot(root))) return false;
        var p = Absolute(root.Path);
        return p is not null && Roots().Any(r => r.Reason == root.Reason && r.Path.Equals(p, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Test seam: the project-marker walk above a tool-reported root stops at this folder (production: null = up to
    /// the drive root). The test machine's own folders above the sandbox may be repositories.
    /// </summary>
    internal string? MarkerFloor { get; init; }

    /// <summary>
    /// A tool-reported folder is used only when its own name mentions "cache", it lies on a local fixed drive (never a
    /// UNC path; checked before any file-system access), passes the root checks, and neither it nor any folder above
    /// it holds a project / environment marker (markers in the profile, Users or drive root are ignored, R14).
    /// </summary>
    private string? ToolRoot(string? output)
    {
        var abs = Absolute(output);
        if (abs is null || !OnLocalFixedDrive(abs)) return null;
        var p = LongForm(abs);
        if (p is null || !System.IO.Path.GetFileName(p).Contains("cache", StringComparison.OrdinalIgnoreCase)) return null;
        return OnLocalFixedDrive(p) && IsUsableRoot(p) && !InsideProject(p) ? p : null;
    }

    private static bool OnLocalFixedDrive(string p)
    {
        if (p.StartsWith(@"\\", StringComparison.Ordinal) || p.StartsWith("//", StringComparison.Ordinal)) return false;
        var root = System.IO.Path.GetPathRoot(p);
        if (root is not { Length: 3 } || root[1] != ':' || !char.IsAsciiLetter(root[0])) return false;
        try { return new DriveInfo(root).DriveType == DriveType.Fixed; }
        catch (Exception) { return false; }
    }

    /// <summary>True when the folder or an ancestor directly holds a project marker; an unreadable folder counts as one.</summary>
    private bool InsideProject(string path)
    {
        var floor = MarkerFloor is null ? null : PathUtil.Normalize(MarkerFloor);
        for (var d = path; !string.IsNullOrEmpty(d); d = System.IO.Path.GetDirectoryName(d))
        {
            if (floor is not null && !PathUtil.IsSameOrUnder(d, floor)) break;
            if (_broadRoots.Contains(d)) continue;
            try
            {
                foreach (var c in new DirectoryInfo(d).EnumerateFileSystemInfos("*", CacheDetector.ListAll))
                    if (Scanning.ProjectMarkers.IsMarker(c.Name, c is DirectoryInfo)) return true;
            }
            catch (Exception)
            {
                return true;
            }
        }
        return false;
    }

    private bool IsUsableRoot(string p)
    {
        if (PathUtil.IsDriveRoot(p)) return false;
        foreach (var b in _baseFolders)
            if (PathUtil.IsSameOrUnder(b, p)) return false; // p is a base folder or above one
        // Exists, is not a link, and no link above it either (final path == requested path).
        try { return NoFollowFs.IsExactDirectory(p); }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// The path with every 8.3 short segment expanded (protection rules and the base-folder guard compare long forms).
    /// When it cannot be expanded: null if any segment still contains '~' (could be a short name), else unchanged.
    /// </summary>
    private static string? LongForm(string? p)
    {
        if (p is null) return null;
        string? longPath = null;
        try { longPath = NoFollowFs.LongPath(p); }
        catch (Exception) { /* treated as not expandable */ }
        if (longPath is not null && Path.IsPathFullyQualified(longPath)) return PathUtil.Normalize(longPath);
        return p.Contains('~') ? null : p;
    }

    private static string? SafeRun(Func<string, string?> runTool, string command)
    {
        try { return runTool(command); }
        catch (Exception) { return null; }
    }

    /// <summary>Normalized fully qualified path (first non-empty line of <paramref name="raw"/>), or null.</summary>
    private static string? Absolute(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var line = raw.Split('\n', '\r').Select(l => l.Trim().Trim('"').Trim()).FirstOrDefault(l => l.Length > 0);
        if (line is null) return null;
        try { return System.IO.Path.IsPathFullyQualified(line) ? PathUtil.Normalize(line) : null; }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// Production <c>runTool</c>: runs one of the known commands (<c>npm config get cache</c>, <c>pip cache dir</c>) by
    /// resolving <c>npm.cmd</c> / <c>pip.exe</c> on PATH and starting it directly (no shell string), with a 5 s timeout.
    /// Returns the first non-empty output line when it is an existing absolute directory, otherwise null. Never throws.
    /// </summary>
    public static string? RunTool(string command) =>
        RunTool(command, Environment.GetEnvironmentVariable("PATH"), TimeSpan.FromSeconds(5));

    internal static string? RunTool(string command, string? pathVariable, TimeSpan timeout)
    {
        try
        {
            if (command is null || !KnownTools.TryGetValue(command, out var tool)) return null;
            var exe = FindOnPath(tool.Exe, pathVariable);
            if (exe is null) return null;

            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                WorkingDirectory = System.IO.Path.GetDirectoryName(exe)!,
            };
            foreach (var a in tool.Args) psi.ArgumentList.Add(a);
            psi.Environment["PYTHONIOENCODING"] = "utf-8";

            using var p = Process.Start(psi);
            if (p is null) return null;
            p.StandardInput.Close();
            var stdout = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeout))
            {
                try { p.Kill(entireProcessTree: true); } catch (Exception) { /* already gone */ }
                return null;
            }
            if (!stdout.Wait(timeout)) return null;

            var line = stdout.Result.Split('\n', '\r').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
            if (line is null || !System.IO.Path.IsPathFullyQualified(line) || !Directory.Exists(line)) return null;
            return PathUtil.Normalize(line);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>First fully qualified PATH directory holding <paramref name="exe"/>; relative entries are ignored.</summary>
    private static string? FindOnPath(string exe, string? pathVariable)
    {
        if (string.IsNullOrWhiteSpace(pathVariable)) return null;
        foreach (var raw in pathVariable.Split(';'))
        {
            var dir = raw.Trim().Trim('"').Trim();
            try
            {
                if (dir.Length == 0 || !System.IO.Path.IsPathFullyQualified(dir)) continue;
                var candidate = System.IO.Path.Combine(dir, exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch (Exception) { /* malformed entry */ }
        }
        return null;
    }
}
