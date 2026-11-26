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

/// <summary>One JSON file per session (<c>&lt;32 hex&gt;.json</c>) in <paramref name="directory"/>; sessions older than 30 days are dropped.</summary>
public sealed partial class UninstallSessionStore(string directory, Func<DateTime> clock)
{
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
        Directory.CreateDirectory(directory);
        var target = PathOf(s.Id);
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(s, Json));
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public UninstallSession? Load(string id) => IdPattern().IsMatch(id) ? Read(PathOf(id), id) : null;

    public IReadOnlyList<UninstallSession> LoadAll()
    {
        var result = new List<UninstallSession>();
        if (!Directory.Exists(directory)) return result;
        string[] files;
        try { files = Directory.GetFiles(directory, "*.json"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return result; }

        var cutoff = clock() - MaxAge;
        foreach (var file in files)
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (!IdPattern().IsMatch(id)) continue;
            var session = Read(file, id);
            if (session is null || session.CreatedUtc < cutoff) { TryDelete(file); continue; }
            result.Add(session);
        }
        return result;
    }

    public void Delete(string id)
    {
        if (IdPattern().IsMatch(id)) TryDelete(PathOf(id));
    }

    private string PathOf(string id) => Path.Combine(directory, id + ".json");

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
