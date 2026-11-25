using PcCleaner.Core.Suggestions;

namespace PcCleaner.Core.Tests.Fakes;

public sealed class FakeInstalledPrograms(params InstalledProgram[] programs) : IInstalledPrograms
{
    public IReadOnlyList<InstalledProgram> List() => programs;
}
