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
}
