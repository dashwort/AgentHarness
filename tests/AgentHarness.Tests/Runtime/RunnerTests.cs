using AgentHarness.Protocol;
using AgentHarness.Tests.Models;
using AgentHarness.Application;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class RunnerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailingCheckpointNeverPublishesAnUncommittedResult(bool intent)
    {
        var tools = new RunnerCounter();

        var store = new RunnerStore();

        store.BeforeSave = state =>
        {
            bool before = intent && state.Pending != null;

            bool after = !intent && state.Metrics.Actions > 0;

            if (before || after)
            {
                throw new IOException("Checkpoint unavailable.");
            }
        };

        var observer = new PlanObserver(store);

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(new RunnerLoopModel(), tools, store, protocol, new ContextManager(protocol), observer);

        await Assert.ThrowsAsync<IOException>(() => runner.RunAsync(new("fault", "count")));

        Assert.DoesNotContain(observer.Observed, pair => pair.Item.Kind == "tool_result");

        if (intent)
        {
            Assert.Equal(0, tools.Count);

            Assert.DoesNotContain(observer.Observed, pair => pair.Item.Kind == "tool");

            return;
        }

        var started = Assert.Single(observer.Observed, pair => pair.Item.Kind == "tool");

        Assert.NotNull(started.Item.OperationId);

        Assert.Equal(started.Item.OperationId, started.Saved?.PendingOperation?.Id);

        var next = new AgentRunner(new RunnerLoopModel(), tools, store, protocol, new ContextManager(protocol));

        Assert.Equal(Reason.AmbiguousAction, (await next.ResumeAsync("fault")).Stop);

        Assert.Equal(1, tools.Count);
    }

    [Fact]
    public async Task ToolNotificationUsesTheSavedOperation()
    {
        var store = new RunnerStore();

        var observer = new PlanObserver(store);

        var model = new ScenarioModel(new(Call: new("count")), new("done"));

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, new RunnerCounter(), store, protocol, new ContextManager(protocol), observer);

        var final = await runner.RunAsync(new("ok", "count"));

        var id = Assert.Single(final.Evidence).OperationId;

        var start = Assert.Single(observer.Observed, pair => pair.Item.Kind == "tool");

        var result = Assert.Single(observer.Observed, pair => pair.Item.Kind == "tool_result");

        Assert.Equal(id, start.Saved?.PendingOperation?.Id);

        Assert.Equal(id, result.Item.OperationId);

        Assert.Equal(id, Assert.Single(result.Saved!.Evidence).OperationId);

        Assert.Null(result.Saved.Pending);
    }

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
