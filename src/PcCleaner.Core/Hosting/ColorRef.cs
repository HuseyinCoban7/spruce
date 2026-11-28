using System.Globalization;
using System.Text.RegularExpressions;

namespace PcCleaner.Core.Hosting;

/// <summary>Converts CSS-style colors to the Win32 COLORREF layout.</summary>
public static partial class ColorRef
{
    [GeneratedRegex(@"^#[0-9a-fA-F]{6}$")]
    private static partial Regex RgbHex();

    /// <summary>Converts "#RRGGBB" to a COLORREF (0x00BBGGRR).</summary>
    public static uint FromHex(string rgbHex)
    {
        if (rgbHex is null || !RgbHex().IsMatch(rgbHex))
            throw new ArgumentException($"Expected \"#RRGGBB\", got \"{rgbHex}\".", nameof(rgbHex));
        var rgb = uint.Parse(rgbHex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var r = rgb >> 16 & 0xFF;
        var g = rgb >> 8 & 0xFF;
        var b = rgb & 0xFF;
        return b << 16 | g << 8 | r;
    }
}
