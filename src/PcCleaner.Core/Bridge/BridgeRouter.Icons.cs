using System.Text.Json;
using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Bridge;

/// <summary>apps.icons (spec §6.4): the program icons of an already loaded "Uygulamalar" list.</summary>
public sealed partial class BridgeRouter
{
    private readonly AppIconService? _icons;

    /// <summary>
    /// Reads the catalog as last loaded, never refreshing it: a list of another generation is <c>stale</c> (the UI is already
    /// reloading and asks again for the new list). Only apps whose icon was found are in the answer.
    /// </summary>
    private object AppsIcons(JsonElement p)
    {
        Only(p, "generation");
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("generation", out var g) || g.ValueKind != JsonValueKind.Number
            || !g.TryGetInt32(out var generation))
            throw new BridgeException("bad_request", "'generation' must be an integer");
        var apps = Apps();
        var icons = _icons ?? throw new BridgeException("internal", "Icon service not configured");
        if (apps.CurrentApps is not { } list || list.Generation != generation)
            throw new BridgeException("stale", "Application list is out of date; reload it");
        return new { icons = icons.GetDataUris(list.Apps) };
    }
}
