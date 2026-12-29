using AgentHarness.Tests.Models;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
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

        var runner = new AgentRunner(model, tools, tools, new RunnerPolicy(), store, new ContextManager());

        var result = await runner.RunAsync(new Request("one", "count"));

        Assert.Equal(Reason.RepeatedAction, result.Stop);

        Assert.Equal(2, tools.Count);

        store.State = store.State! with
        {
            Pending = new Call("count")
        };

        Assert.Equal(Reason.AmbiguousAction, (await runner.ResumeAsync("one")).Stop);

        Assert.Equal(2, tools.Count);
    }

    [Fact]
    public async Task StopsAlternatingCallsWithIdenticalOutcomes()
    {
        Delta A = new(Call: new("count"));

        Delta B = new(Call: new("count", """{"value":1}"""));

        var model = RecordedResponses.From([A, B, A, B, A, B, new("done")]);

        var tools = new RunnerCounter { Constant = true };

        var runner = new AgentRunner(model, tools, tools, new RunnerPolicy(), new RunnerStore(), new ContextManager());

        var result = await runner.RunAsync(new Request("cycle", "count"));

        Assert.Equal(Reason.RepeatedAction, result.Stop);

        Assert.Equal(4, tools.Count);
    }
}
