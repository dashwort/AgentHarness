using AgentHarness.Protocol;
using AgentHarness.Tests.Models;
using AgentHarness.Application;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class RunnerTests
{
    [Fact]
    public async Task BoundsRepeatedCallsAndResumesWithoutReplayingPendingActions()
    {
        var model = new RunnerLoopModel();

        var tools = new RunnerCounter();

        var store = new RunnerStore();

        var runner = new AgentRunner(model, tools, store, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var result = await runner.RunAsync(new Request("one", "count"));

        Assert.Equal(Reason.RepeatedAction, result.Stop);

        Assert.Equal(2, tools.Count);

        store.State = store.State! with
        {
            Pending = new Call("count")
        };

        var resumed = await runner.ResumeAsync("one");

        Assert.Equal(Reason.AmbiguousAction, resumed.Stop);

        Assert.Equal(TaskOutcome.Blocked, resumed.Outcome);

        Assert.Equal(2, tools.Count);
    }

    [Fact]
    public async Task ExceptionAfterEffectLeavesActionPendingUntilResolved()
    {
        var tools = new RunnerCounter { ThrowAfterEffect = true };

        var store = new RunnerStore();

        var runner = new AgentRunner(new RunnerLoopModel(), tools, store, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var result = await runner.RunAsync(new Request("uncertain", "count"));

        Assert.Equal(Reason.AmbiguousAction, result.Stop);

        Assert.Equal("count", store.State!.Pending?.Name);

        Assert.Equal(TaskOutcome.Blocked, (await runner.ResumeAsync("uncertain")).Outcome);

        Assert.Equal(1, tools.Count);
    }

    [Fact]
    public async Task StopsAlternatingCallsWithIdenticalOutcomes()
    {
        Delta A = new(Call: new("count"));

        Delta B = new(Call: new("count", """{"value":1}"""));

        var model = RecordedResponses.From([A, B, A, B, A, B, new("done")]);

        var tools = new RunnerCounter { Constant = true };

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var result = await runner.RunAsync(new Request("cycle", "count"));

        Assert.Equal(Reason.RepeatedAction, result.Stop);

        Assert.Equal(4, tools.Count);
    }
}
