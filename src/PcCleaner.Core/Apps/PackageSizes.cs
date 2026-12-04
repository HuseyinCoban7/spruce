using System.Text.Json;

namespace PcCleaner.Core.Apps;

/// <summary>
/// Installed size of Store packages, by package full name (which carries the version: an update is measured anew). A size not
/// known yet is measured in the background, one package at a time, so the app list never waits for it; it shows up in a later
/// list. Sizes are kept in <c>cacheFile</c> (JSON <c>{fullName: bytes}</c>) between sessions; with no cache file (the elevated
/// copy when that file is a link, R35) only for this session.
/// </summary>
public sealed class PackageSizes
{
    private const long MaxCacheBytes = 4 * 1024 * 1024;

    private readonly string? _cacheFile;
    private readonly Func<string, long?> _measure;
    private readonly object _gate = new();
    private readonly Dictionary<string, long> _sizes;
    private readonly Dictionary<string, string> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failed = new(StringComparer.Ordinal);
    private bool _running;
    private Task _worker = Task.CompletedTask;

    /// <param name="measure">Bytes in a package folder, or null when it cannot be measured; see <see cref="MeasureFolder"/>.</param>
    public PackageSizes(string? cacheFile, Func<string, long?> measure)
    {
        _cacheFile = cacheFile;
        _measure = measure;
        _sizes = Load(cacheFile);
    }

    /// <summary>
    /// The package's size when known; otherwise null, and its folder is queued for measuring. A folder that could not be
    /// measured is not tried again in this session.
    /// </summary>
    public long? Get(string packageFullName, string installedLocation)
    {
        if (string.IsNullOrWhiteSpace(packageFullName)) return null;
        lock (_gate)
        {
            if (_sizes.TryGetValue(packageFullName, out var bytes)) return bytes;
            if (string.IsNullOrWhiteSpace(installedLocation) || _failed.Contains(packageFullName)) return null;
            _pending.TryAdd(packageFullName, installedLocation);
            if (!_running)
            {
                _running = true;
                _worker = Task.Run(Drain);
            }
            return null;
        }
    }

    /// <summary>Test seam: completes when the measurements queued so far are done and saved. The app never waits on it.</summary>
    public Task Idle
    {
        get { lock (_gate) return _worker; }
    }

    private void Drain()
    {
        var dirty = false;
        try
        {
            while (true)
            {
                KeyValuePair<string, string> next;
                lock (_gate)
                {
                    if (_pending.Count == 0)
                    {
                        if (!dirty) { _running = false; return; }
                        next = default;
                    }
                    else next = _pending.First();
                }

                if (next.Key is null)
                {
                    // Saved outside the lock; anything queued meanwhile is picked up by the next turn.
                    Save();
                    dirty = false;
                    continue;
                }

                long? size;
                try { size = _measure(next.Value); }
                catch (Exception) { size = null; }
                lock (_gate)
                {
                    _pending.Remove(next.Key);
                    if (size is >= 0) { _sizes[next.Key] = size.Value; dirty = true; }
                    else _failed.Add(next.Key);
                }
            }
        }
        catch (Exception)
        {
            lock (_gate) _running = false;
        }
    }

    private static Dictionary<string, long> Load(string? file)
    {
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        if (file is null) return sizes;
        try
        {
            var info = new FileInfo(file);
            // Larger than any real cache (a few KB): treated as empty, like a corrupt one.
            if (!info.Exists || info.Length > MaxCacheBytes) return sizes;
            var read = JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(file));
            foreach (var (name, bytes) in read ?? [])
                if (!string.IsNullOrWhiteSpace(name) && bytes >= 0) sizes[name] = bytes;
        }
        catch (Exception) { /* unreadable cache: everything is measured again */ }
        return sizes;
    }

    private void Save()
    {
        if (_cacheFile is null) return;
        try
        {
            string json;
            lock (_gate) json = JsonSerializer.Serialize(_sizes);
            Directory.CreateDirectory(Path.GetDirectoryName(_cacheFile)!);
            var temp = _cacheFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream))
                    writer.Write(json);
                File.Move(temp, _cacheFile, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
        catch (Exception) { /* not saved: measured again next session */ }
    }

    /// <summary>
    /// Total length of the files under <paramref name="folder"/>, read only, links (junctions, symlinks) not followed. Null
    /// unless it is an existing drive-letter folder on a <see cref="DriveType.Fixed"/> drive with no link on its path, and on
    /// any read error (a partial sum would pass for the real size).
    /// </summary>
    public static long? MeasureFolder(string folder, Func<string, DriveType?> driveType)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal) || folder.StartsWith("//", StringComparison.Ordinal)
                || !Path.IsPathFullyQualified(folder))
                return null;
            if (Path.GetPathRoot(folder) is not { Length: > 0 } root || driveType(root) != DriveType.Fixed) return null;
            var dir = new DirectoryInfo(folder);
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0 || ReparsePoints.AnyAbove(dir.FullName)) return null;

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint,
            };
            long total = 0;
            foreach (var f in dir.EnumerateFiles("*", options)) total += f.Length;
            return total;
        }
        catch (Exception) { return null; }
    }
}
