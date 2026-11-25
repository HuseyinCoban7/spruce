using System.Text.Json;
using System.Text.Json.Serialization;
using PcCleaner.Core.Safety;

namespace PcCleaner.Core.Bridge;

internal static class BridgeJson
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }
}

/// <summary>Protocol error; <see cref="Code"/> is one of bad_request, unknown_method, scan_busy, no_scan, not_found.</summary>
internal sealed class BridgeException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed record ChildItem(string Name, string FullPath, long SizeBytes, bool IsDirectory, long FileCount, DateTime LastUsedUtc = default);

/// <summary>A folder's children plus copies of its per-category and per-age byte totals, taken under the map lock.</summary>
public sealed record ChildListing(string Path, long SizeBytes, long SmallFilesBytes, int SmallFilesCount, IReadOnlyList<ChildItem> Items,
                                  long[] CategoryBytes, long[] AgeBytes);

internal sealed record ProtectionDto(ProtectionReason Reason, bool Contains, bool Exact);

internal sealed record ChildItemDto(string Name, string FullPath, long SizeBytes, bool IsDirectory, long FileCount, ProtectionDto? Protection, bool IsPersonal, string? LastUsedUtc);

internal sealed record RestDto(int Count, long SizeBytes);

internal sealed record BreakdownDto(long[] Categories, long[] Ages);
