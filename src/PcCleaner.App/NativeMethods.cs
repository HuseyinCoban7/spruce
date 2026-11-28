using System.Runtime.InteropServices;

namespace PcCleaner.App;

internal static class NativeMethods
{
    [DllImport("shell32.dll", EntryPoint = "SetCurrentProcessExplicitAppUserModelID", CharSet = CharSet.Unicode)]
    private static extern int SetAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string appId);

    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    internal static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);

    /// <summary>
    /// Reads icon resources from an exe / dll / ico as a data file (never runs it). <paramref name="index"/> &lt; 0 is a resource id.
    /// Returns the number of icons extracted; 0 when the file has none or is missing, <see cref="uint.MaxValue"/> on error.
    /// </summary>
    [DllImport("user32.dll", EntryPoint = "PrivateExtractIconsW", CharSet = CharSet.Unicode)]
    internal static extern uint PrivateExtractIcons(string fileName, int index, int cxIcon, int cyIcon, out IntPtr hIcon,
        out uint iconId, uint icons, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DestroyIcon(IntPtr hIcon);

    /// <summary>Sets the process AUMID. A failing HRESULT is only traced: the app works without it.</summary>
    public static void SetCurrentProcessExplicitAppUserModelID(string appId)
    {
        var hr = SetAppUserModelId(appId);
        if (hr < 0) System.Diagnostics.Debug.WriteLine($"SetCurrentProcessExplicitAppUserModelID failed: 0x{hr:X8}");
    }
}
