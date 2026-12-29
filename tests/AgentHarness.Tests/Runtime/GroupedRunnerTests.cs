using AgentHarness.Protocol;
using AgentHarness.Application;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class GroupedRunnerTests
{
    [Fact]
    public async Task ProcessesNewEvidenceAfterARepeatedPrefix()
    {
        var tools = new GroupedReadTools();

        var model = new GroupedReadModel(Read("a"), Read("b"))
        {
            ReadTurns = 3,
            FinalBatch = [Read("a"), Read("c")]
        };

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("prefix", "read inputs"));

        Assert.Equal(Reason.Completed, state.Stop);

        Assert.Equal("c", tools.Paths.Last());
    }

    [Theory]
    [InlineData(false, Reason.RepeatedAction)]
    [InlineData(true, Reason.Completed)]
    public async Task StopsOnlyUnchangedReadBatches(bool changing, Reason stop)
    {
        var tools = new GroupedReadTools { Changing = changing };

        var model = new GroupedReadModel(Read("a"), Read("b"), Read("c")) { ReadTurns = 5 };

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("batch", "read inputs"));

        Assert.Equal(stop, state.Stop);

        Assert.Equal(changing ? 15 : 6, tools.Paths.Count);
    }

    [Fact]
    public async Task RunsReadsAndRecordsBothResults()
    {
        var tools = new GroupedReadTools();

        var model = new GroupedReadModel(Read("a"), Read("b"));

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("group", "read both"));

        Assert.Equal(Reason.Completed, state.Stop);

        Assert.Equal(new[] { "a", "b" }, tools.Paths);

        Assert.Equal(4, state.History.Length);
    }

    [Fact]
    public async Task StopsGroupAfterDeniedRead()
    {
        var tools = new GroupedReadTools { DeniedPath = "a" };

        var model = new GroupedReadModel(Read("a"), Read("b"));

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("denied", "read both"));

        Assert.Empty(tools.Paths);

        Assert.Equal(1, state.Metrics.Denials);
    }

    [Fact]
    public async Task MixedActionsRunOnlyTheFirstAndRequireReplanning()
    {
        var tools = new GroupedReadTools();

        var model = new GroupedReadModel(Read("a"), new(BuiltinToolNames.WriteFile, """{"path":"b"}"""));

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("mixed", "read"));

        Assert.Equal(new[] { "a" }, tools.Paths);

        Assert.Equal(Reason.Completed, state.Stop);

        Assert.Contains("separately", state.Unresolved);
    }

    [Fact]
    public async Task MixedActionsDoNotBypassDenial()
    {
        var tools = new GroupedReadTools { DeniedPath = "a" };

        var model = new GroupedReadModel(Read("a"), new(BuiltinToolNames.WriteFile, """{"path":"b"}"""));

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("mixed-denied", "read"));

        Assert.Empty(tools.Paths);

        Assert.Equal(1, state.Metrics.Denials);
    }

    private static Call Read(string path)
    {
        var call = new Call(BuiltinToolNames.ReadFile, Wire.Encode(new
        {
            path
        }));

        return call;
    }
}
