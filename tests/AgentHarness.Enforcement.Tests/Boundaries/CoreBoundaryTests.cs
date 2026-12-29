using Xunit;

namespace AgentHarness.Enforcement.Tests.Boundaries;

public sealed class CoreBoundaryTests
{
    [Fact]
    public void DomainCannotDependOnApplication()
    {
        var sources = new (string, string)[]
        {
            ("Domain", "namespace Example; public class Entity { public Service Value; }"),
            ("Application", "namespace Example; public class Service {}")
        };

        Assert.NotEmpty(SourceBoundaries.FindDependencies(sources, "Domain", "Application"));
    }

    [Theory]
    [InlineData("Domain", "Application")]
    [InlineData("Domain", "Ports")]
    [InlineData("Ports", "Application")]
    public void CoreLayersRespectDependencyDirection(string from, string forbidden)
    {
        var root = FindRoot();

        var sources = new[] { "Domain", "Application", "Ports" }.SelectMany(layer =>
            Directory.EnumerateFiles(Path.Combine(root, "src", "AgentHarness." + layer), "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"))
                .Select(file => (layer, File.ReadAllText(file))));

        var dependencies = SourceBoundaries.FindDependencies(sources, from, forbidden);

        Assert.Empty(dependencies);
    }

    internal static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "AgentHarness.slnx")))
        {
            directory = directory.Parent;
        }

        var root = directory?.FullName ?? throw new DirectoryNotFoundException("Solution root not found.");

        return root;
    }
}
