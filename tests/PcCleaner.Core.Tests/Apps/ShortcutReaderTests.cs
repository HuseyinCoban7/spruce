using System.Runtime.InteropServices;
using PcCleaner.Core.Apps;

namespace PcCleaner.Core.Tests.Apps;

public sealed class ShortcutReaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcc-lnk-" + Guid.NewGuid().ToString("N"));

    public ShortcutReaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ShellLinkReader_ReadsTarget()
    {
        var target = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var lnk = Path.Combine(_dir, "t.lnk");
        var shellType = Type.GetTypeFromProgID("WScript.Shell")!;
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic link = shell.CreateShortcut(lnk);
        link.TargetPath = target;
        link.Save();

        var reader = new ShellLinkReader();
        Assert.Equal(target, reader.TargetOf(lnk), ignoreCase: true);

        var bad = Path.Combine(_dir, "bad.lnk");
        File.WriteAllText(bad, "not a shortcut");
        Assert.Null(reader.TargetOf(bad));
        Assert.Null(reader.TargetOf(Path.Combine(_dir, "missing.lnk")));
    }

    [Fact]
    public void ShellLinkReader_ReadsAppId()
    {
        var target = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var withId = Path.Combine(_dir, "id.lnk");
        var plain = Path.Combine(_dir, "plain.lnk");
        LinkWriter.Save(withId, target, "Test.PcCleaner.App");
        LinkWriter.Save(plain, target, null);

        var reader = new ShellLinkReader();
        Assert.Equal("Test.PcCleaner.App", reader.AppIdOf(withId));
        Assert.Equal(target, reader.TargetOf(withId), ignoreCase: true);
        Assert.Null(reader.AppIdOf(plain));

        var bad = Path.Combine(_dir, "bad.lnk");
        File.WriteAllText(bad, "not a shortcut");
        Assert.Null(reader.AppIdOf(bad));
        Assert.Null(reader.AppIdOf(Path.Combine(_dir, "missing.lnk")));
    }

    [Fact]
    public void ShellLinkReader_AppId_ReadAgainOnlyWhenFileChanges()
    {
        var target = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var lnk = Path.Combine(_dir, "id.lnk");
        LinkWriter.Save(lnk, target, "Test.PcCleaner.First");
        var reader = new ShellLinkReader();
        Assert.Equal("Test.PcCleaner.First", reader.AppIdOf(lnk));

        // Same write time and length: the cached id, the file is not opened again (its bytes are no shortcut now).
        var written = File.GetLastWriteTimeUtc(lnk);
        File.WriteAllBytes(lnk, new byte[new FileInfo(lnk).Length]);
        File.SetLastWriteTimeUtc(lnk, written);
        Assert.Equal("Test.PcCleaner.First", reader.AppIdOf(lnk));

        // A rewritten shortcut is read again.
        File.Delete(lnk);
        LinkWriter.Save(lnk, target, "Test.PcCleaner.Second");
        File.SetLastWriteTimeUtc(lnk, written.AddMinutes(1));
        Assert.Equal("Test.PcCleaner.Second", reader.AppIdOf(lnk));

        // A deleted shortcut has no id.
        File.Delete(lnk);
        Assert.Null(reader.AppIdOf(lnk));
    }

    /// <summary>Writes a shortcut, with System.AppUserModel.ID when <c>appId</c> is given, through the shell's own link object.</summary>
    private static class LinkWriter
    {
        public static void Save(string lnk, string target, string? appId)
        {
            var obj = new ShellLink();
            try
            {
                ((IShellLinkW)obj).SetPath(target);
                if (appId is not null)
                {
                    var store = (IPropertyStore)obj;
                    var key = new PropertyKey { FormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), PropertyId = 5 };
                    var value = new PropVariant { VarType = 31, Pointer = Marshal.StringToCoTaskMemUni(appId) };
                    try
                    {
                        store.SetValue(ref key, ref value);
                        store.Commit();
                    }
                    finally { PropVariantClear(ref value); }
                }
                ((IPersistFile)obj).Save(lnk, true);
            }
            finally { Marshal.ReleaseComObject(obj); }
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant pvar);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey
        {
            public Guid FormatId;
            public uint PropertyId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropVariant
        {
            public ushort VarType;
            public ushort Reserved1, Reserved2, Reserved3;
            public IntPtr Pointer;
            public IntPtr Pointer2;
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            void GetPath(IntPtr pszFile, int cch, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription(IntPtr pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory(IntPtr pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments(IntPtr pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation(IntPtr pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out uint cProps);
            void GetAt(uint iProp, out PropertyKey pkey);
            void GetValue(ref PropertyKey key, out PropVariant pv);
            void SetValue(ref PropertyKey key, ref PropVariant pv);
            void Commit();
        }

        [ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPersistFile
        {
            void GetClassID(out Guid pClassID);
            [PreserveSig] int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
            void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
            void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
        }
    }
}
