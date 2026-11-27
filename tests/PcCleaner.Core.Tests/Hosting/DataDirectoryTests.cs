using PcCleaner.Core.Hosting;

namespace PcCleaner.Core.Tests.Hosting;

public class DataDirectoryTests
{
    private const string Local = @"C:\Users\u\AppData\Local";
    private static readonly string Default = Path.Combine(Local, "PCCleaner");

    private static string? Resolve(string? env) => DataDirectory.Resolve(_ => env, Local);

    [Fact]
    public void NoEnv_UsesDefault() => Assert.Equal(Default, Resolve(null));

    [Fact]
    public void EmptyEnv_UsesDefault() => Assert.Equal(Default, Resolve(""));

    [Fact]
    public void FullyQualifiedDriveLetterPath_IsUsed() => Assert.Equal(@"C:\tmp\x", Resolve(@"C:\tmp\x"));

    /// <summary>Set but unusable must fail closed: never quietly fall back to the real data folder.</summary>
    [Theory]
    [InlineData("relative")]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\?\C:\x")]
    [InlineData(@"\\?\UNC\s\x")]
    [InlineData("C:/tmp/x")]
    [InlineData("C:")]
    [InlineData("C:tmp")]
    [InlineData(" ")]
    public void SetButInvalid_IsNull(string env) => Assert.Null(Resolve(env));

    [Fact]
    public void ReadsTheDocumentedVariable()
    {
        string? asked = null;
        DataDirectory.Resolve(n => { asked = n; return null; }, Local);
        Assert.Equal("PCCLEANER_DATA_DIR", asked);
    }
}
