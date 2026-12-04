using System.Text.Json;

namespace PcCleaner.Core.Settings;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    /// <summary>Null: <see cref="InMemory"/>, nothing is read from or written to disk.</summary>
    private readonly string? _filePath;
    private AppSettings? _memory;

    public SettingsStore(string filePath) => _filePath = filePath;

    private SettingsStore() => _filePath = null;

    /// <summary>
    /// Settings that start from the defaults and live only as long as this object (R35): the elevated copy's choice when
    /// settings.json is a link, which it must neither read nor write through.
    /// </summary>
    public static SettingsStore InMemory() => new();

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
