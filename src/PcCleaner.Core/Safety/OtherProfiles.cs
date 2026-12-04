namespace PcCleaner.Core.Safety;

/// <summary>
/// Other accounts' profile folders next to this account's (design note 2026-12-04, option E). The elevated scan sees every
/// account's files; the elevated copy's page runs de-elevated, where any program of this user could read it, and the
/// history it writes is the user's own file. So below another account's profile root only that root and its total show.
/// Shared folders (Public, Default, All Users) are no account's.
/// </summary>
public sealed class OtherProfiles
{
    private static readonly string[] Shared = ["Public", "Default", "Default User", "All Users"];

    private readonly string _usersRoot;
    private readonly string _ownName;
    private readonly string _publicName;

    /// <param name="ownProfile">This account's profile, e.g. <c>C:\Users\u</c>; its parent is the folder of profiles.</param>
    /// <param name="publicDir">The shared Public folder.</param>
    public OtherProfiles(string ownProfile, string publicDir)
    {
        var own = Path.TrimEndingDirectorySeparator(ownProfile);
        _usersRoot = Path.GetDirectoryName(own) ?? own;
        _ownName = Path.GetFileName(own);
        _publicName = Path.GetFileName(Path.TrimEndingDirectorySeparator(publicDir));
    }

    /// <summary>The other account's profile root <paramref name="path"/> is (or is inside), spelled as in the path; else null.</summary>
    public string? RootOf(string path)
    {
        var p = Path.TrimEndingDirectorySeparator(path);
        if (p.Length <= _usersRoot.Length + 1 || p[_usersRoot.Length] != '\\'
            || !p.StartsWith(_usersRoot, StringComparison.OrdinalIgnoreCase))
            return null;
        var slash = p.IndexOf('\\', _usersRoot.Length + 1);
        var name = slash < 0 ? p[(_usersRoot.Length + 1)..] : p[(_usersRoot.Length + 1)..slash];
        if (name.Equals(_ownName, StringComparison.OrdinalIgnoreCase) || name.Equals(_publicName, StringComparison.OrdinalIgnoreCase)
            || Shared.Contains(name, StringComparer.OrdinalIgnoreCase))
            return null;
        return slash < 0 ? p : p[..slash];
    }

    /// <summary>Strictly below another account's profile root.</summary>
    public bool IsInside(string path) =>
        RootOf(path) is { } root && Path.TrimEndingDirectorySeparator(path).Length > root.Length;

    /// <summary><paramref name="path"/>, or the other account's profile root it is inside.</summary>
    public string Redact(string path) => RootOf(path) ?? path;
}
