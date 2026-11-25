using System.Runtime.InteropServices;

namespace PcCleaner.Core.Tests.Fakes;

/// <summary>Runs only when the temp volume generates 8.3 short names.</summary>
public sealed class ShortNamesFactAttribute : FactAttribute
{
    public ShortNamesFactAttribute()
    {
        if (!ShortNames.Available) Skip = "8.3 short names are disabled on the temp volume";
    }
}

public static class ShortNames
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathNameW(string longPath, [Out] char[] buffer, uint size);

    /// <summary>The 8.3 form of an existing path, or the input when it has none.</summary>
    public static string Of(string path)
    {
        var buf = new char[1024];
        var n = GetShortPathNameW(path, buf, (uint)buf.Length);
        return n == 0 || n >= buf.Length ? path : new string(buf, 0, (int)n);
    }

    public static bool Available
    {
        get
        {
            var dir = Path.Combine(Path.GetTempPath(), "pccleaner-shortname-probe-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                return Of(dir).Contains('~');
            }
            catch (Exception) { return false; }
            finally
            {
                try { Directory.Delete(dir); } catch (Exception) { /* best effort */ }
            }
        }
    }
}
