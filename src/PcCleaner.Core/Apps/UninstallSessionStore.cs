using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PcCleaner.Core.Apps;

public enum SessionStep { UninstallerRunning, Removed, StillInstalled, StoppedWaiting, NeedsAdmin, UninstallerMissing, Failed, Cleaned }

public sealed record UninstallSession(string Id, UninstallSnapshot Snapshot, SessionStep Step, bool RebootPending,
    bool AdminLeftoversRemain, string? BackupFolder, DateTime CreatedUtc, DateTime UpdatedUtc)
{
    /// <summary>A session whose leftover scan is still open.</summary>
    public bool IsPending => Step == SessionStep.Removed || (Step == SessionStep.Cleaned && AdminLeftoversRemain);
}

/// <summary>
/// One JSON file per session (<c>&lt;32 hex&gt;.json</c>) in <paramref name="directory"/>; sessions older than 30 days are dropped.
/// A null <paramref name="directory"/> (the elevated copy does not trust the folder, spec §2.5 F3) keeps sessions in memory for
/// this run only and never touches the disk.
/// </summary>
public sealed partial class UninstallSessionStore(string? directory, Func<DateTime> clock)
{
    private readonly Dictionary<string, UninstallSession> _memory = new(StringComparer.Ordinal);

    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);
    private static readonly TimeSpan MaxClockSkew = TimeSpan.FromDays(1);
    private const long MaxFileBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Json = Options();

    private static JsonSerializerOptions Options()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }

    [GeneratedRegex(@"^[0-9a-f]{32}\z")]
    private static partial Regex IdPattern();

    public static string NewId() => Guid.NewGuid().ToString("N");

    public void Save(UninstallSession s)
    {
        if (!IdPattern().IsMatch(s.Id)) throw new ArgumentException("Invalid session id", nameof(s));
        if (directory is null)
        {
            lock (_memory) _memory[s.Id] = s;
            return;
        }
        Directory.CreateDirectory(directory);
        var target = PathOf(directory, s.Id);
        // A fresh random temp name that must be new: nothing planted in advance is ever written through.
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream))
                writer.Write(JsonSerializer.Serialize(s, Json));
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public UninstallSession? Load(string id)
    {
        if (!IdPattern().IsMatch(id)) return null;
        if (directory is not null) return Read(PathOf(directory, id), id);
        lock (_memory) return _memory.GetValueOrDefault(id);
    }

    public IReadOnlyList<UninstallSession> LoadAll()
    {
        var result = new List<UninstallSession>();
        if (directory is null)
        {
            var cutoff = clock() - MaxAge;
            lock (_memory) result.AddRange(_memory.Values.Where(s => s.CreatedUtc >= cutoff));
            return result;
        }
        if (!Directory.Exists(directory)) return result;
        string[] files;
        try { files = Directory.GetFiles(directory, "*.json"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return result; }

        var oldest = clock() - MaxAge;
        foreach (var file in files)
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (!IdPattern().IsMatch(id)) continue;
            var session = Read(file, id);
            // Null: Read already deleted a bad file; one it could not open right now is kept for the next time.
            if (session is null) continue;
            if (session.CreatedUtc < oldest) { TryDelete(file); continue; }
            result.Add(session);
        }
        return result;
    }

    public void Delete(string id)
    {
        if (!IdPattern().IsMatch(id)) return;
        if (directory is null)
        {
            lock (_memory) _memory.Remove(id);
            return;
        }
        TryDelete(PathOf(directory, id));
    }

    private static string PathOf(string directory, string id) => Path.Combine(directory, id + ".json");

    /// <summary>The session in the file, or null (and the file deleted) when it is oversized, corrupt, for another id or implausible.</summary>
    private UninstallSession? Read(string file, string id)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists) return null;
            if (info.Length > MaxFileBytes) { TryDelete(file); return null; }
            UninstallSession? s;
            try { s = JsonSerializer.Deserialize<UninstallSession>(File.ReadAllText(file), Json); }
            catch (JsonException) { s = null; }
            if (s is null || s.Id != id || !IsPlausible(s)) { TryDelete(file); return null; }
            return s;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    private bool IsPlausible(UninstallSession s) =>
        s.Snapshot is { } n
        && Enum.IsDefined(s.Step) && Enum.IsDefined(n.Kind) && Enum.IsDefined(n.Scope)
        && !string.IsNullOrWhiteSpace(n.DisplayName) && !string.IsNullOrWhiteSpace(n.ProductName)
        && n.ExePaths is not null && n.Shortcuts is not null && n.StartupValues is not null && n.Services is not null && n.Tasks is not null
        && s.CreatedUtc <= clock() + MaxClockSkew;

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
