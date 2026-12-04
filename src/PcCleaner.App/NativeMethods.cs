using System.Runtime.InteropServices;
using System.Security.Principal;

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

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, [MarshalAs(UnmanagedType.Bool)] bool inherit);

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyEnvironmentBlock(IntPtr environment);

    /// <summary>Far above any real environment (32 767 characters per variable); a longer block is treated as unreadable.</summary>
    private const int MaxBlockChars = 4 * 1024 * 1024;

    /// <summary>
    /// The environment Windows builds for this process's account from the registry (system variables, then
    /// <c>HKCU\Environment</c> and the volatile ones), with nothing inherited from this process: what an elevated relaunch
    /// gets (R34). <c>name=value\0…\0</c>, up to but not including the closing NUL; null when it cannot be built.
    /// </summary>
    internal static string? FreshEnvironmentBlock()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!CreateEnvironmentBlock(out var block, identity.Token, inherit: false) || block == IntPtr.Zero) return null;
        try
        {
            // UTF-16 entries, each ended by a NUL; an empty entry (two NULs in a row, or one at the start) ends the block.
            for (var i = 0; i < MaxBlockChars; i++)
            {
                if (Marshal.ReadInt16(block, i * 2) != 0) continue;
                if (i == 0 || Marshal.ReadInt16(block, (i - 1) * 2) == 0) return Marshal.PtrToStringUni(block, i);
            }
            return null;
        }
        finally
        {
            DestroyEnvironmentBlock(block);
        }
    }

    /// <summary>Sets the process AUMID. A failing HRESULT is only traced: the app works without it.</summary>
    public static void SetCurrentProcessExplicitAppUserModelID(string appId)
    {
        var hr = SetAppUserModelId(appId);
        if (hr < 0) System.Diagnostics.Debug.WriteLine($"SetCurrentProcessExplicitAppUserModelID failed: 0x{hr:X8}");
    }
}
