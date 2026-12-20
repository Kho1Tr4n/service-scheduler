using System.Reflection;

namespace Scheduler.UnitTests.Architecture;

public class DomainDependencyTests
{
    private static readonly string[] AllowedPrefixes = ["System", "netstandard", "mscorlib"];

    [Fact]
    public void AC1_DomainAssembly_ReferencesNoFrameworkOrThirdPartyAssemblies()
    {
        var domain = Assembly.Load("Scheduler.Domain");

        var disallowed = domain.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(name => !AllowedPrefixes.Any(p => name == p || name.StartsWith(p + ".")))
            .ToList();

        Assert.Empty(disallowed);
    }
}
