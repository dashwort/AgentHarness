using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Models;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Core.Application;
using AgentHarness.Core.Ports.Outbound;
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
    [InlineData("AgentHarness.Core", "AgentHarness.Adapters")]
    public void InnerAssembliesCannotDependOnOuterAssemblies(string inner, string outer)
    {
        var source = Types().That().ResideInAssembly(System.Reflection.Assembly.Load(inner).FullName!);

        var forbidden = Types().That().ResideInAssembly(System.Reflection.Assembly.Load(outer).FullName!);

        IArchRule rule = Types().That().Are(source).Should().NotDependOnAny(forbidden).Because("dependencies must point inward");

        rule.Check(Architecture);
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