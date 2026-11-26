using Microsoft.Win32;

namespace PcCleaner.Core.Tests.Fakes;

/// <summary>Scratch key HKCU\Software\PcCleanerTests\&lt;guid&gt;, deleted on dispose. Never touches HKLM.</summary>
public sealed class TestRegistryKey : IDisposable
{
    private const string Root = @"Software\PcCleanerTests";

    public TestRegistryKey()
    {
        Path = Root + "\\" + Guid.NewGuid().ToString("N");
        Key = Registry.CurrentUser.CreateSubKey(Path);
    }

    public RegistryKey Key { get; }

    /// <summary>Sub path under HKCU.</summary>
    public string Path { get; }

    public void Dispose()
    {
        Key.Dispose();
        try { Registry.CurrentUser.DeleteSubKeyTree(Path, throwOnMissingSubKey: false); } catch (Exception) { /* best effort */ }
    }
}
