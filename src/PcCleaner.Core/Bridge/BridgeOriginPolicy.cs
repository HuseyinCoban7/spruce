namespace PcCleaner.Core.Bridge;

public static class BridgeOriginPolicy
{
    /// <summary>True only when scheme, host (case-insensitive) and port match exactly. Malformed input is rejected.</summary>
    public static bool IsAllowed(string sourceUri, string expectedOrigin)
    {
        if (!Uri.TryCreate(sourceUri, UriKind.Absolute, out var src)) return false;
        if (!Uri.TryCreate(expectedOrigin, UriKind.Absolute, out var exp)) return false;
        return string.Equals(src.Scheme, exp.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(src.Host, exp.Host, StringComparison.OrdinalIgnoreCase)
            && src.Port == exp.Port;
    }
}
