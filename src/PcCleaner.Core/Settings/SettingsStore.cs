using System.Text.Json;

namespace PcCleaner.Core.Settings;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    /// <summary>Null: <see cref="InMemory"/>, nothing is read from or written to disk.</summary>
    private readonly string? _filePath;
    private AppSettings? _memory;

    public SettingsStore(string filePath) => _filePath = filePath;

    private SettingsStore(AppSettings? seed)
    {
        _filePath = null;
        _memory = seed;
    }

    /// <summary>
    /// Settings that start from <paramref name="seed"/> (default: the defaults) and live only as long as this object (R35):
    /// nothing is ever written to disk.
    /// </summary>
    public static SettingsStore InMemory(AppSettings? seed = null) => new(seed);

    /// <summary>Larger than any real settings file: such a file is not read (a link could point at anything).</summary>
    private const long MaxSeedBytes = 4 * 1024 * 1024;

    /// <summary>
    /// The elevated copy's store when settings.json is a link (R35): the user's current settings are read once from
    /// <paramref name="filePath"/> (reading through the link is harmless; only writing through it is not), so the protection
    /// list still applies, and every change stays in memory. <paramref name="seeded"/> is false when nothing usable could be
    /// read (missing, unreadable, over 4 MB or not valid settings JSON): the store then starts from the defaults, with an
    /// empty protection list, and the caller must say so. The file is never moved, written or flagged.
    /// </summary>
    public static SettingsStore InMemoryFrom(string filePath, out bool seeded)
    {
        AppSettings? read = null;
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= MaxSeedBytes)
            {
                using var reader = new StreamReader(stream);
                read = Parse(reader.ReadToEnd());
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
        seeded = read is not null;
        return new SettingsStore(read);
    }

    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCCleaner", "settings.json");

    /// <summary>
    /// True once <see cref="Load"/> found unparseable JSON: the file was moved to <c>&lt;name&gt;.bad</c> and
    /// defaults were returned, so the user's protection list is gone and they should be told.
    /// </summary>
    public bool LoadedFromCorruptFile { get; private set; }

    /// <summary>Missing or corrupt file yields defaults; never throws. A corrupt file is kept as <c>&lt;name&gt;.bad</c>.</summary>
    public AppSettings Load()
    {
        try { return ReadStrict(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    /// <summary>
    /// Like <see cref="Load"/> (missing file = defaults, corrupt JSON = <c>.bad</c> + defaults) but rethrows I/O and
    /// access errors: a file that exists and cannot be read must never be replaced by defaults.
    /// </summary>
    private AppSettings ReadStrict()
    {
        if (_filePath is null) return _memory ?? new AppSettings();
        string text;
        try
        {
            if (!File.Exists(_filePath)) return new AppSettings();
            text = File.ReadAllText(_filePath);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new AppSettings(); // vanished between the check and the read
        }

        var parsed = Parse(text);
        if (parsed is null)
        {
            LoadedFromCorruptFile = true;
            try { File.Move(_filePath, _filePath + ".bad", overwrite: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* keep defaults; next Save overwrites */ }
            return new AppSettings();
        }
        return parsed;
    }

    /// <summary>Null when <paramref name="text"/> is not valid settings JSON; an empty/"null" document yields defaults.</summary>
    private static AppSettings? Parse(string text)
    {
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(text, Json);
            return s is null ? new AppSettings() : s with { UserProtectedPaths = s.UserProtectedPaths ?? new() };
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Defaults when the file is missing, corrupt or unreadable. Never writes, moves or flags anything, so a
    /// headless or background reader cannot disturb the user's file (unlike <see cref="Load"/>).
    /// </summary>
    public AppSettings LoadReadOnly()
    {
        if (_filePath is null) return _memory ?? new AppSettings();
        try
        {
            if (!File.Exists(_filePath)) return new AppSettings();
            return Parse(File.ReadAllText(_filePath)) ?? new AppSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    private readonly object _updateGate = new();

    /// <summary>
    /// Read-modify-write under one lock, so independent writers (protection list, threshold) never clobber each
    /// other's fields. Throws when the existing file cannot be read, instead of overwriting it with defaults.
    /// </summary>
    public void Update(Func<AppSettings, AppSettings> change)
    {
        lock (_updateGate) Save(change(ReadStrict()));
    }

    internal void Save(AppSettings s)
    {
        if (_filePath is null)
        {
            _memory = s;
            return;
        }
        var dir = Path.GetDirectoryName(Path.GetFullPath(_filePath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // A fresh random temp name that must be new: nothing planted in advance is ever written through.
        var tmp = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream))
                writer.Write(JsonSerializer.Serialize(s, Json));
            File.Move(tmp, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
