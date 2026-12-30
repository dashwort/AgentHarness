using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Protocol;
using AgentHarness.Tests.Models;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class RegistrationTests
{
    [Theory]
    [InlineData("./a")]
    [InlineData("sub/../a")]
    [InlineData("sub\\..\\A")]
    public async Task EquivalentResourcesCannotBeGrouped(string alias)
    {
        var tools = new GroupedReadTools();

        var model = new GroupedReadModel(Read("a"), Read(alias));

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        await runner.RunAsync(new("group", "read"));

        Assert.Equal(["a"], tools.Paths);
    }

    [Fact]
    public async Task CompareOnlyTheExecutablePrefixOfAnUnsafeBatch()
    {
        var tools = new GroupedReadTools();

        var model = new GroupedReadModel(Read("a"), Read("sub/../a")) { ReadTurns = 6 };

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("group", "read"));

        Assert.Equal(Reason.RepeatedAction, state.Stop);

        Assert.Equal(2, tools.Paths.Count);
    }

    [Fact]
    public async Task AReadNameCannotGrantPermissionToGroup()
    {
        var tools = new RunnerCounter { Tools = [new("read_file", "read", Initial: true, Effect: ToolEffect.Write)] };

        var model = new GroupedReadModel(Read("a"), Read("b"));

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        await runner.RunAsync(new("group", "read"));

        Assert.Equal(1, tools.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task SemanticReadsIgnoreJsonFormattingButPreserveOriginalCalls(int limit)
    {
        var tools = new GroupedReadTools();

        var first = new Call("read_file", """{ "path":"a", "offset":0 }""");

        var second = new Call("read_file", """{"offset":0,"path":"a"}""");

        var model = new ScenarioModel(new(Call: first), new(Call: second), new(Call: first), new("done"));

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("repeat", "read", new(Repeats: limit)));

        Assert.Equal(Reason.RepeatedAction, state.Stop);

        Assert.Equal(limit, state.Evidence.Length);

        Assert.Equal(first.Arguments, state.Evidence[0].Invocation!.Arguments);
    }

    [Fact]
    public async Task FreshProviderIdsDoNotResetSingleReadLimits()
    {
        var tools = new GroupedReadTools();

        var model = new GroupedReadModel(Read("a")) { ReadTurns = 5 };

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("repeat", "read"));

        Assert.Equal(Reason.RepeatedAction, state.Stop);

        Assert.Equal(2, tools.Paths.Count);

        Assert.NotEqual(state.Evidence[0].ProviderCallId, state.Evidence[1].ProviderCallId);
    }

    [Fact]
    public async Task SaveCompletedPlanChangesBeforePublishing()
    {
        var store = new RunnerStore();

        var observer = new PlanObserver(store);

        var model = RecordedResponses.From([new(Call: new("create_plan", """{"steps":["Inspect"]}""")),
            new(Call: new("complete_step")), new("Done")]);

        var runner = new AgentRunner(model, new RunnerCounter(), store, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()), observer);

        await runner.RunAsync(new("group", "read")
        {
            Planning = PlanningMode.Required
        });

        Assert.Equal(3, observer.Checkpoints.Count);

        Assert.All(observer.Checkpoints, Assert.True);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task RenamedInspectionUsesOnlyDeclaredResourceAndGrouping(bool group, int expected)
    {
        Tool lookup = new("lookup", "inspect", Initial: true, Effect: ToolEffect.Inspect)
        {
            Registration = new("key", IndependentRead: group)
        };

        var tools = new RunnerCounter { Tools = [lookup] };

        var model = new GroupedReadModel(new("lookup", """{"key":"a","path":"ignored"}"""), new("lookup", """{"key":"b"}"""));

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("group", "read"));

        Assert.Equal(expected, tools.Count);

        Assert.Equal("a", state.Evidence[0].Resource);
    }

    [Fact]
    public async Task ResumingWithDifferentGroupingRulesIsRejected()
    {
        Tool lookup = new("lookup", "inspect", Initial: true, Effect: ToolEffect.Inspect);

        var tools = new RunnerCounter { Tools = [lookup] };

        var store = new RunnerStore();

        var model = new GroupedReadModel(new Call("lookup"));

        var runner = new AgentRunner(model, tools, store, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        await runner.RunAsync(new("group", "read", new(Turns: 1)));

        var replacement = lookup with
        {
            Registration = new("key", IndependentRead: true)
        };

        var changed = new AgentRunner(model, new RunnerCounter { Tools = [replacement] }, store, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        Assert.Equal(Reason.ConfigurationChanged, (await changed.ResumeAsync("group")).Stop);
    }

    private static Call Read(string path)
    {
        var call = new Call("read_file", Wire.Encode(new
        {
            path
        }));

        return call;
    }
}
