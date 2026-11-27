using System.Text.RegularExpressions;
using PcCleaner.Core.Settings;

namespace PcCleaner.Core.Safety;

public sealed class ProtectionService
{
    private static readonly string[] EnvVarNames =
        ["JAVA_HOME", "JDK_HOME", "ANDROID_HOME", "ANDROID_SDK_ROOT", "MAVEN_HOME", "M2_HOME", "GRADLE_HOME", "NVM_HOME", "PYTHONHOME"];

    private static readonly string[] DriveRootNames =
        ["System Volume Information", "$Recycle.Bin", "pagefile.sys", "hiberfil.sys", "swapfile.sys"];

    private static readonly Regex VarRef = new("%([^%]+)%", RegexOptions.Compiled);

    private readonly SettingsStore _settings;
    private readonly object _gate = new();
    /// <summary>Replaced as a whole (never mutated) by <see cref="ReloadAutoRules"/>, so readers see the old or the new array.</summary>
    private volatile Rule[] _autoRules;

    /// <summary>Exact rules protect the folder itself only; otherwise the whole subtree.</summary>
    private readonly record struct Rule(string Root, ProtectionReason Reason, string Name, bool Exact = false, bool IdeConfig = false)
    {
        public bool Matches(string normalizedPath) =>
            Exact ? normalizedPath.Equals(Root, StringComparison.OrdinalIgnoreCase) : PathUtil.IsSameOrUnder(normalizedPath, Root);
    }
    private readonly string? _packagesDir;
    /// <summary>The Windows directory (normalized) and its <c>Temp</c> folder, the only place the R23 carve-out applies.</summary>
    private readonly string? _windowsDir;
    private readonly string? _windowsTemp;
    /// <summary>The two Start Menu <c>Programs</c> folders, and the System rule roots <see cref="ProtectionWaiver.StartMenuEntry"/> may drop.</summary>
    private readonly string[] _startMenuPrograms;
    private readonly string[] _startMenuWaivedRoots;
    private List<string> _userPaths;
    private Rule[] _userRules = [];

    /// <param name="readOnlySettings">
    /// Reads the user paths with <see cref="SettingsStore.LoadReadOnly"/>: a corrupt settings file is neither moved nor
    /// flagged. For the headless scan, which must never touch the user's settings.
    /// </param>
    public ProtectionService(IEnvironmentInfo env, SettingsStore settings, bool readOnlySettings = false)
    {
        _settings = settings;
        _autoRules = BuildAutoRules(env);
        var localAppData = Absolute(env.LocalAppData);
        if (localAppData is not null) _packagesDir = Path.Combine(localAppData, "Packages");

        var roamingAppData = Absolute(env.RoamingAppData);
        var programData = Absolute(env.ProgramData);
        const string StartMenu = @"Microsoft\Windows\Start Menu\Programs";
        _startMenuPrograms = new[] { roamingAppData, programData }
            .OfType<string>().Select(r => Absolute(Path.Combine(r, StartMenu))).OfType<string>().ToArray();
        _startMenuWaivedRoots = new[] { roamingAppData is null ? null : Path.Combine(roamingAppData, "Microsoft", "Windows"),
                programData is null ? null : Path.Combine(programData, "Microsoft") }
            .Select(Absolute).OfType<string>().ToArray();

        _windowsDir = Absolute(env.WindowsDir);
        if (_windowsDir is not null && !PathUtil.IsDriveRoot(_windowsDir)) _windowsTemp = Path.Combine(_windowsDir, "Temp");

        var loaded = readOnlySettings ? _settings.LoadReadOnly() : _settings.Load();
        _userPaths = loaded.UserProtectedPaths.Select(Absolute).OfType<string>().ToList();
        RebuildUserRules();
    }

    /// <summary>Builds the automatic (non-user) rule set from the environment.</summary>
    private static Rule[] BuildAutoRules(IEnvironmentInfo env)
    {
        var vars = new Dictionary<string, string>(env.EnvironmentVariables, StringComparer.OrdinalIgnoreCase);
        var profile = Absolute(env.UserProfile);

        var rules = new List<Rule>();

        // Never lock a whole drive or the whole profile through a too-broad entry.
        bool TooBroad(string p) => PathUtil.IsDriveRoot(p) || (profile is not null && p.Equals(profile, StringComparison.OrdinalIgnoreCase));
        void AddBroadChecked(string? raw, ProtectionReason reason, string rule)
        {
            var p = Absolute(Expand(raw, vars));
            if (p is not null && !TooBroad(p)) rules.Add(new Rule(p, reason, rule));
        }
        void Add(string? p, ProtectionReason reason, string rule, bool exact = false, bool ide = false)
        {
            var n = Absolute(p);
            if (n is not null) rules.Add(new Rule(n, reason, rule, exact, ide));
        }

        // System
        Add(env.WindowsDir, ProtectionReason.System, "Windows");
        AddSystemFolders(env, profile, (p, reason, rule, exact) => Add(p, reason, rule, exact));

        // Environment variables
        foreach (var name in EnvVarNames)
            if (vars.TryGetValue(name, out var v)) AddBroadChecked(v, ProtectionReason.EnvironmentVariable, "%" + name + "%");
        if (vars.TryGetValue("PATH", out var path))
            foreach (var entry in path.Split(';'))
                AddBroadChecked(entry.Trim().Trim('"').Trim(), ProtectionReason.EnvironmentVariable, "PATH");

        // Dev tools
        foreach (var d in env.DevToolInstallDirs) AddBroadChecked(d.Trim().Trim('"'), ProtectionReason.DevTool, "Dev tool install");
        if (profile is not null) Add(Path.Combine(profile, ".jdks"), ProtectionReason.DevTool, @"%USERPROFILE%\.jdks");
        var local = Absolute(env.LocalAppData);
        if (local is not null) Add(Path.Combine(local, "Android", "Sdk"), ProtectionReason.DevTool, @"%LOCALAPPDATA%\Android\Sdk");

        // Dev config
        if (profile is not null)
            foreach (var rel in new[] { ".ssh", ".gitconfig", ".npmrc", @".m2\settings.xml", @".gradle\gradle.properties", ".vscode" })
                Add(Path.Combine(profile, rel), ProtectionReason.DevConfig, @"%USERPROFILE%\" + rel, ide: rel == ".vscode");
        var roaming = Absolute(env.RoamingAppData);
        if (roaming is not null)
        {
            Add(Path.Combine(roaming, "JetBrains"), ProtectionReason.DevConfig, @"%APPDATA%\JetBrains", ide: true);
            Add(Path.Combine(roaming, @"Code\User"), ProtectionReason.DevConfig, @"%APPDATA%\Code\User", ide: true);
        }

        // WSL
        if (local is not null) Add(Path.Combine(local, "Docker", "wsl"), ProtectionReason.Wsl, @"%LOCALAPPDATA%\Docker\wsl");

        return rules.ToArray();
    }

    /// <summary>Rebuilds the automatic rules from a fresh environment snapshot (dev tools may have been uninstalled). User rules stay as they are.</summary>
    public void ReloadAutoRules(IEnvironmentInfo env) => _autoRules = BuildAutoRules(env);

    public IReadOnlyList<string> UserPaths
    {
        get { lock (_gate) return _userPaths.ToArray(); }
    }

    public void AddUserPath(string path)
    {
        var n = PathUtil.Normalize(path);
        lock (_gate)
        {
            if (_userPaths.Any(p => p.Equals(n, StringComparison.OrdinalIgnoreCase))) return;
            List<string> next = null!;
            // Persist first (a failed save changes nothing) and merge with the on-disk list: if the startup read
            // failed, _userPaths is empty and writing it alone would wipe the user's protection list.
            _settings.Update(cur =>
            {
                next = MergeWithDisk(cur);
                if (!next.Any(p => p.Equals(n, StringComparison.OrdinalIgnoreCase))) next.Add(n);
                return cur with { UserProtectedPaths = next.ToList() };
            });
            _userPaths = next;
            RebuildUserRules();
        }
    }

    public void RemoveUserPath(string path)
    {
        var n = PathUtil.Normalize(path);
        lock (_gate)
        {
            List<string> next = null!;
            // Same as AddUserPath: persist first, and start from the on-disk list so a failed startup read
            // cannot turn a removal into a wipe.
            _settings.Update(cur =>
            {
                next = MergeWithDisk(cur).Where(p => !p.Equals(n, StringComparison.OrdinalIgnoreCase)).ToList();
                return cur with { UserProtectedPaths = next.ToList() };
            });
            _userPaths = next;
            RebuildUserRules();
        }
    }

    /// <summary>On-disk user paths first, then any in-memory ones the file lacks (case-insensitive, normalized).</summary>
    private List<string> MergeWithDisk(AppSettings onDisk)
    {
        var merged = onDisk.UserProtectedPaths.Select(Absolute).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var p in _userPaths)
            if (!merged.Any(m => m.Equals(p, StringComparison.OrdinalIgnoreCase))) merged.Add(p);
        return merged;
    }

    /// <summary>
    /// Most specific (longest) matching rule, or null when the path may be touched. On equal length a subtree rule
    /// wins over a folder-only (exact) one, so a user rule on e.g. Documents reports <see cref="ProtectionReason.User"/>.
    /// </summary>
    public ProtectionInfo? Check(string path) => CheckCore(PathUtil.Normalize(path), windowsTempCarveOut: false);

    /// <summary>
    /// <see cref="Check"/> with one narrow <paramref name="waiver"/> (<see cref="ProtectionWaiver.None"/> = exactly <see cref="Check"/>).
    /// <see cref="ProtectionWaiver.IdeConfig"/> ignores only the IDE settings rules; <see cref="ProtectionWaiver.StartMenuEntry"/> ignores
    /// only the System rules rooted at <c>%APPDATA%\Microsoft\Windows</c> / <c>%ProgramData%\Microsoft</c>, and only for a path
    /// <see cref="IsStartMenuEntry"/> accepts. User rules and every other rule still apply.
    /// </summary>
    public ProtectionInfo? CheckWaiving(string path, ProtectionWaiver waiver) =>
        CheckCore(PathUtil.Normalize(path), windowsTempCarveOut: false, waiver);

    /// <summary>
    /// True when the path is protected only by IDE settings rules: protected by <see cref="Check"/>, free under the
    /// <see cref="ProtectionWaiver.IdeConfig"/> waiver, and (for a folder) holding nothing else protected.
    /// </summary>
    public bool IsIdeConfigOnly(string path) =>
        Check(path) is not null
        && CheckWaiving(path, ProtectionWaiver.IdeConfig) is null
        && FindProtectedWithinWaiving(path, ProtectionWaiver.IdeConfig) is null;

    /// <summary>
    /// True for a path <see cref="ProtectionWaiver.StartMenuEntry"/> can apply to: strictly under a Start Menu <c>Programs</c>
    /// folder (the folder itself never qualifies), and an existing folder or a <c>.lnk</c> file. Fails closed: anything
    /// else (a non-shortcut file, a path that is neither) does not qualify.
    /// </summary>
    public bool IsStartMenuEntry(string path)
    {
        var p = PathUtil.Normalize(path);
        if (!_startMenuPrograms.Any(r => !p.Equals(r, StringComparison.OrdinalIgnoreCase) && PathUtil.IsSameOrUnder(p, r)))
            return false;
        // No alternate data streams ("x.exe:y.lnk"): a ':' may only be the drive colon.
        if (p.IndexOf(':', 2) >= 0) return false;
        return Path.GetExtension(Path.GetFileName(p)).Equals(".lnk", StringComparison.OrdinalIgnoreCase) || Directory.Exists(p);
    }

    /// <summary>
    /// For a Start Menu folder about to be recycled whole: a hit when it holds anything but shortcuts
    /// (<c>.lnk</c>, <c>desktop.ini</c>), any reparse point, or when it cannot be enumerated (fail closed).
    /// </summary>
    private static ProtectionInfo? FindNonShortcutWithin(string dir)
    {
        try
        {
            var stack = new Stack<string>();
            stack.Push(dir);
            while (stack.Count > 0)
            {
                foreach (var e in new DirectoryInfo(stack.Pop()).EnumerateFileSystemInfos())
                {
                    if (e.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        return new ProtectionInfo(ProtectionReason.System, "Start Menu folder holds a link: " + e.Name);
                    if (e is DirectoryInfo) { stack.Push(e.FullName); continue; }
                    if (!e.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                        && !e.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                        return new ProtectionInfo(ProtectionReason.System, "Start Menu folder holds a non-shortcut: " + e.Name);
                }
            }
            return null;
        }
        catch (Exception) { return Unverifiable; }
    }

    /// <summary>True when <paramref name="r"/> is dropped for <paramref name="p"/> under <paramref name="waiver"/>.</summary>
    private bool IsWaived(Rule r, ProtectionWaiver waiver, bool startMenuApplies) => waiver switch
    {
        ProtectionWaiver.IdeConfig => r.IdeConfig,
        ProtectionWaiver.StartMenuEntry => startMenuApplies && r.Reason == ProtectionReason.System && !r.Exact
            && _startMenuWaivedRoots.Any(w => w.Equals(r.Root, StringComparison.OrdinalIgnoreCase)),
        _ => false,
    };

    /// <summary>
    /// R23 carve-out, used only by the Windows Temp cache path (<see cref="Suggestions.CacheDetector"/> and
    /// <see cref="Suggestions.CacheCleaner"/> for the <c>WindowsTemp</c> root). For a path at or below
    /// <c>&lt;WindowsDir&gt;\Temp</c> it is <see cref="Check"/> without the automatic rules rooted exactly at the Windows
    /// directory: the System "Windows" rule and an environment-variable / PATH entry naming the Windows directory itself
    /// (the default PATH does). Every other rule still applies: user rules, rules rooted at or below Windows\Temp, dev
    /// tools, dev config, WSL, ext4.vhdx, any other System rule. Any other path gets the full <see cref="Check"/>.
    /// </summary>
    public ProtectionInfo? CheckInWindowsTemp(string path)
    {
        var p = PathUtil.Normalize(path);
        return CheckCore(p, windowsTempCarveOut: _windowsTemp is not null && PathUtil.IsSameOrUnder(p, _windowsTemp));
    }

    /// <summary>True for an automatic rule the Windows Temp carve-out drops (see <see cref="CheckInWindowsTemp"/>).</summary>
    private bool IsWindowsDirRule(Rule r) =>
        _windowsDir is not null && r.Root.Equals(_windowsDir, StringComparison.OrdinalIgnoreCase)
        && r.Reason is ProtectionReason.System or ProtectionReason.EnvironmentVariable;

    private ProtectionInfo? CheckCore(string p, bool windowsTempCarveOut, ProtectionWaiver waiver = ProtectionWaiver.None)
    {
        var startMenu = waiver == ProtectionWaiver.StartMenuEntry && IsStartMenuEntry(p);
        (string Rule, ProtectionReason Reason, int Len, bool Exact)? best = null;
        void Consider(ProtectionReason reason, string rule, int len, bool exact = false)
        {
            if (best is null || len > best.Value.Len || (len == best.Value.Len && best.Value.Exact && !exact))
                best = (rule, reason, len, exact);
        }

        Rule[] user;
        lock (_gate) user = _userRules;
        foreach (var r in _autoRules)
            if (r.Matches(p) && !(windowsTempCarveOut && IsWindowsDirRule(r)) && !IsWaived(r, waiver, startMenu)) Consider(r.Reason, r.Name, r.Root.Length, r.Exact);
        foreach (var r in user)
            if (r.Matches(p)) Consider(r.Reason, r.Name, r.Root.Length, r.Exact);

        // Drive-root system entries, by path shape <X>:\<name>
        if (p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] == '\\')
        {
            var rest = p[3..];
            var first = rest.Split('\\', 2)[0];
            foreach (var n in DriveRootNames)
                if (first.Equals(n, StringComparison.OrdinalIgnoreCase)) Consider(ProtectionReason.System, @"<drive>:\" + n, 3 + n.Length);
        }

        // %LOCALAPPDATA%\Packages\*CanonicalGroupLimited*
        if (_packagesDir is not null && !p.Equals(_packagesDir, StringComparison.OrdinalIgnoreCase)
            && PathUtil.IsSameOrUnder(p, _packagesDir))
        {
            var seg = p[(_packagesDir.Length + 1)..].Split('\\', 2)[0];
            if (seg.Contains("CanonicalGroupLimited", StringComparison.OrdinalIgnoreCase))
                Consider(ProtectionReason.Wsl, @"%LOCALAPPDATA%\Packages\*CanonicalGroupLimited*", _packagesDir.Length + 1 + seg.Length);
        }

        // ext4.vhdx anywhere
        if (Path.GetFileName(p).Equals("ext4.vhdx", StringComparison.OrdinalIgnoreCase))
            Consider(ProtectionReason.Wsl, "ext4.vhdx", p.Length);

        return best is { } b ? new ProtectionInfo(b.Reason, b.Rule, b.Exact) : null;
    }

    /// <summary>
    /// First protection rule whose root lies strictly below <paramref name="directoryPath"/>: recycling the
    /// directory would take that protected item with it. Null for non-directories or when nothing protected is inside.
    /// </summary>
    private static readonly ProtectionInfo Unverifiable = new(ProtectionReason.System, "could not verify contents");

    // Test seams: let tests make the on-disk scans throw.
    internal Func<string, string, IEnumerable<string>> EnumerateDirectories { get; set; } =
        (d, pattern) => Directory.EnumerateDirectories(d, pattern);
    internal Func<string, string, EnumerationOptions, IEnumerable<string>> EnumerateFiles { get; set; } =
        (d, pattern, o) => Directory.EnumerateFiles(d, pattern, o);

    public ProtectionInfo? FindProtectedWithin(string directoryPath) => FindProtectedWithinCore(directoryPath, ProtectionWaiver.None);

    /// <summary><see cref="FindProtectedWithin"/> under a narrow <paramref name="waiver"/> (see <see cref="CheckWaiving"/>).</summary>
    public ProtectionInfo? FindProtectedWithinWaiving(string directoryPath, ProtectionWaiver waiver) => FindProtectedWithinCore(directoryPath, waiver);

    private ProtectionInfo? FindProtectedWithinCore(string directoryPath, ProtectionWaiver waiver)
    {
        var dir = PathUtil.Normalize(directoryPath);
        if (!Directory.Exists(dir)) return null;

        var startMenu = waiver == ProtectionWaiver.StartMenuEntry && IsStartMenuEntry(dir);
        Rule[] user;
        lock (_gate) user = _userRules;
        foreach (var r in _autoRules.Concat(user))
            if (!r.Root.Equals(dir, StringComparison.OrdinalIgnoreCase) && PathUtil.IsSameOrUnder(r.Root, dir) && !IsWaived(r, waiver, startMenu))
                return new ProtectionInfo(r.Reason, r.Name);

        // The StartMenuEntry waiver covers a folder only when recycling it takes nothing but shortcuts along.
        if (startMenu && FindNonShortcutWithin(dir) is { } nonShortcut) return nonShortcut;

        if (PathUtil.IsDriveRoot(dir))
            return new ProtectionInfo(ProtectionReason.System, @"<drive>:\" + DriveRootNames[0]);

        // %LOCALAPPDATA%\Packages\*CanonicalGroupLimited* (pattern rule, resolved on disk)
        if (_packagesDir is not null && PathUtil.IsSameOrUnder(_packagesDir, dir) && Directory.Exists(_packagesDir))
        {
            try
            {
                var hit = EnumerateDirectories(_packagesDir, "*CanonicalGroupLimited*").FirstOrDefault();
                if (hit is not null) return new ProtectionInfo(ProtectionReason.Wsl, @"%LOCALAPPDATA%\Packages\*CanonicalGroupLimited*");
            }
            catch (Exception) { return Unverifiable; } // fail closed
        }

        // ext4.vhdx anywhere below
        try
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            if (EnumerateFiles(dir, "ext4.vhdx", opts).Any())
                return new ProtectionInfo(ProtectionReason.Wsl, "ext4.vhdx");
        }
        catch (Exception) { return Unverifiable; } // fail closed

        return null;
    }

    /// <summary>
    /// Cheap, in-memory variant of <see cref="FindProtectedWithin"/> for listings: the first auto/user rule whose root
    /// lies strictly below <paramref name="directoryPath"/>. No disk I/O (no ext4.vhdx search, no Packages scan).
    /// </summary>
    public ProtectionInfo? FindRuleRootWithin(string directoryPath)
    {
        var dir = PathUtil.Normalize(directoryPath);

        Rule[] user;
        lock (_gate) user = _userRules;
        foreach (var r in _autoRules.Concat(user))
            if (!r.Root.Equals(dir, StringComparison.OrdinalIgnoreCase) && PathUtil.IsSameOrUnder(r.Root, dir))
                return new ProtectionInfo(r.Reason, r.Name);

        if (PathUtil.IsDriveRoot(dir))
            return new ProtectionInfo(ProtectionReason.System, @"<drive>:\" + DriveRootNames[0]);
        return null;
    }

    private static void AddSystemFolders(IEnvironmentInfo env, string? profile, Action<string?, ProtectionReason, string, bool> add)
    {
        const ProtectionReason Sys = ProtectionReason.System;
        void Exact(string? p, string name) => add(p, Sys, name, true);
        void Tree(string? p, string name) => add(p, Sys, name, false);
        string? Sub(string? parent, string rel) => string.IsNullOrWhiteSpace(parent) ? null : Path.Combine(parent, rel);

        var drive = env.SystemDrive;
        var users = Sub(drive, "Users");
        Exact(users, @"%SystemDrive%\Users");
        Exact(env.ProgramData, "%ProgramData%");
        Exact(env.ProgramFiles, "%ProgramFiles%");
        Exact(env.ProgramFilesX86, "%ProgramFiles(x86)%");
        Exact(env.PublicDir, "%PUBLIC%");
        Exact(profile, "%USERPROFILE%");
        Exact(Sub(profile, "AppData"), @"%USERPROFILE%\AppData");
        Exact(env.RoamingAppData, "%APPDATA%");
        Exact(env.LocalAppData, "%LOCALAPPDATA%");
        Exact(Sub(profile, @"AppData\LocalLow"), @"%USERPROFILE%\AppData\LocalLow");
        foreach (var (k, v) in env.KnownFolders) Exact(v, k.ToString());
        if (!string.IsNullOrWhiteSpace(env.OneDriveDir)) Exact(env.OneDriveDir, "OneDrive");

        Tree(Sub(users, "Default"), @"%SystemDrive%\Users\Default");
        Tree(Sub(drive, "Recovery"), @"%SystemDrive%\Recovery");
        Tree(Sub(drive, "Boot"), @"%SystemDrive%\Boot");
        Tree(Sub(drive, "$WinREAgent"), @"%SystemDrive%\$WinREAgent");
        Tree(Sub(drive, "Config.Msi"), @"%SystemDrive%\Config.Msi");
        Tree(Sub(env.ProgramData, "Microsoft"), @"%ProgramData%\Microsoft");
        Tree(Sub(env.ProgramFiles, "WindowsApps"), @"%ProgramFiles%\WindowsApps");
        foreach (var (pf, label) in new[] { (env.ProgramFiles, "%ProgramFiles%"), (env.ProgramFilesX86, "%ProgramFiles(x86)%") })
        {
            Tree(Sub(pf, "Common Files"), label + @"\Common Files");
            Tree(Sub(pf, "Windows Defender"), label + @"\Windows Defender");
        }

        // Per-user Windows data: DPAPI keys, credentials, certificates, shell state.
        foreach (var rel in new[] { "Protect", "Credentials", "Crypto", "SystemCertificates", "Windows" })
            Tree(Sub(env.RoamingAppData, @"Microsoft\" + rel), @"%APPDATA%\Microsoft\" + rel);
        Tree(Sub(env.LocalAppData, @"Microsoft\Windows"), @"%LOCALAPPDATA%\Microsoft\Windows");
        Tree(Sub(env.LocalAppData, @"Microsoft\Credentials"), @"%LOCALAPPDATA%\Microsoft\Credentials");
        // This app's own data (settings, WebView2 profiles).
        Tree(Sub(env.LocalAppData, "PCCleaner"), @"%LOCALAPPDATA%\PCCleaner");
        // Edge / WebView2 runtime (this app's UI depends on it) and its updater.
        foreach (var rel in new[] { "Edge", "EdgeWebView", "EdgeUpdate" })
            Tree(Sub(env.ProgramFilesX86, @"Microsoft\" + rel), @"%ProgramFiles(x86)%\Microsoft\" + rel);
        // The Store-app container root itself; individual app packages stay recyclable.
        Exact(Sub(env.LocalAppData, "Packages"), @"%LOCALAPPDATA%\Packages");
    }

    private void RebuildUserRules() =>
        _userRules = _userPaths.Select(p => new Rule(p, ProtectionReason.User, p)).ToArray();

    /// <summary>Normalized absolute path, or null when empty / not absolute.</summary>
    private static string? Absolute(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return null;
        try { return Path.IsPathFullyQualified(p) ? PathUtil.Normalize(p) : null; }
        catch (ArgumentException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    private static string? Expand(string? raw, Dictionary<string, string> vars)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = VarRef.Replace(raw.Trim().Trim('"'), m =>
            vars.TryGetValue(m.Groups[1].Value, out var v) ? v
            : Environment.GetEnvironmentVariable(m.Groups[1].Value) ?? m.Value);
        return s;
    }
}
