using System.Diagnostics;
using PcCleaner.Core.Hosting;

namespace PcCleaner.App;

/// <summary>Paints the native title bar in the app's dark palette. Unsupported attributes (older Windows) are only traced.</summary>
internal static class DarkTitleBar
{
    private const int UseImmersiveDarkMode = 20;
    private const int BorderColor = 34;
    private const int CaptionColor = 35;
    private const int TextColor = 36;

    public static void Apply(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        Set(hwnd, UseImmersiveDarkMode, 1);
        Set(hwnd, CaptionColor, ColorRef.FromHex("#0c0d10"));
        Set(hwnd, TextColor, ColorRef.FromHex("#9aa0ab"));
        Set(hwnd, BorderColor, ColorRef.FromHex("#262830"));
    }

    private static void Set(IntPtr hwnd, int attribute, uint value)
    {
        var hr = NativeMethods.DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(uint));
        if (hr < 0) Debug.WriteLine($"DwmSetWindowAttribute({attribute}) failed: 0x{hr:X8}");
    }
}
