using AgentHarness.Adapters.Models;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Application;
using AgentHarness.Ports.Outbound;
using ArchUnitNET.Fluent;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnit;
using Xunit;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace AgentHarness.Enforcement.Tests.Boundaries;

public sealed class AssemblyBoundaryTests
{
    private static readonly ArchUnitNET.Domain.Architecture Architecture = new ArchLoader().LoadAssemblies(
        typeof(AgentRunner).Assembly, typeof(HttpModel).Assembly).Build();

    [Theory]
    [InlineData(typeof(AgentRunner), "AgentHarness.Application")]
    [InlineData(typeof(IModelProvider), "AgentHarness.Ports")]
    [InlineData(typeof(AgentHarness.Domain.State), "AgentHarness.Domain")]
    public void RuntimeLayersAreIndependentAssemblies(System.Type type, string assembly)
    {
        Assert.Equal(assembly, type.Assembly.GetName().Name);
    }

    [Theory]
    [InlineData("AgentHarness.Application", "AgentHarness.Adapters")]
    [InlineData("AgentHarness.Adapters", "AgentHarness.Application")]
    public void InnerAssembliesCannotDependOnOuterAssemblies(string inner, string outer)
    {
        var source = Types().That().ResideInAssembly(System.Reflection.Assembly.Load(inner).FullName!);

        var forbidden = Types().That().ResideInAssembly(System.Reflection.Assembly.Load(outer).FullName!);

        IArchRule rule = Types().That().Are(source).Should().NotDependOnAny(forbidden).Because("dependencies must point inward");

        rule.Check(Architecture);
    }

    [Theory]
    [InlineData(typeof(AgentRunner))]
    [InlineData(typeof(IModelProvider))]
    [InlineData(typeof(AgentHarness.Domain.State))]
    public void InnerLayersDoNotBindToSerialization(System.Type type)
    {
        var dependencies = type.Assembly.GetReferencedAssemblies();

        Assert.DoesNotContain(dependencies, dependency => dependency.Name == "System.Text.Json");

        Assert.DoesNotContain(dependencies, dependency => dependency.Name == "AgentHarness.Protocol");
    }

    [Fact]
    public void ExternalAdaptersImplementCorePorts()
    {
        var pairs = new (System.Type Port, System.Type Adapter)[]
        {
            (typeof(IModelProvider), typeof(HttpModel)),
            (typeof(ISessionStore), typeof(Sessions)),
            (typeof(IPermissionPolicy), typeof(Policy))
        };

        Assert.All(pairs, pair => Assert.True(pair.Port.IsAssignableFrom(pair.Adapter)));
    }
}