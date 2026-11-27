using System.Runtime.InteropServices;

namespace PcCleaner.App;

internal static class NativeMethods
{
    [DllImport("shell32.dll", EntryPoint = "SetCurrentProcessExplicitAppUserModelID", CharSet = CharSet.Unicode)]
    private static extern int SetAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string appId);

    /// <summary>Sets the process AUMID. A failing HRESULT is only traced: the app works without it.</summary>
    public static void SetCurrentProcessExplicitAppUserModelID(string appId)
    {
        var hr = SetAppUserModelId(appId);
        if (hr < 0) System.Diagnostics.Debug.WriteLine($"SetCurrentProcessExplicitAppUserModelID failed: 0x{hr:X8}");
    }
}
