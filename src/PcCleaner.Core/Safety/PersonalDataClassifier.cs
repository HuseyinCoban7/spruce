namespace PcCleaner.Core.Safety;

public sealed class PersonalDataClassifier
{
    private readonly string[] _roots;

    public PersonalDataClassifier(IEnvironmentInfo env)
    {
        var roots = env.KnownFolders.Values.ToList();
        if (!string.IsNullOrWhiteSpace(env.OneDriveDir)) roots.Add(env.OneDriveDir);
        _roots = roots
            .Where(r => !string.IsNullOrWhiteSpace(r) && Path.IsPathFullyQualified(r))
            .Select(PathUtil.Normalize)
            .ToArray();
    }

    public bool IsPersonal(string path) => _roots.Any(r => PathUtil.IsSameOrUnder(path, r));

    /// <summary>True when a personal root lies strictly below <paramref name="directoryPath"/>.</summary>
    public bool ContainsPersonal(string directoryPath)
    {
        var d = PathUtil.Normalize(directoryPath);
        return _roots.Any(r => !r.Equals(d, StringComparison.OrdinalIgnoreCase) && PathUtil.IsSameOrUnder(r, d));
    }
}
