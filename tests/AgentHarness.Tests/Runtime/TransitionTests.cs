using AgentHarness.Domain;
using AgentHarness.Application;
using AgentHarness.Protocol;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class TransitionTests
{
    [Fact]
    public void RestorePreservesRevisionAndValidatesAfterAttachingEvidence()
    {
        var snapshot = SessionTransitions.Start(new("test", "read"), "project", "model", "snapshot") with
        {
            Revision = 7,
            Metrics = new(Actions: 1),
            EvidenceStart = 1
        };

        var item = new Evidence(1, "read", ToolEffect.Inspect, null, ToolResultCode.Success, null, null, DateTimeOffset.UtcNow)
        {
            Invocation = new("read"),
            Revision = 5,
            OperationId = "action"
        };

        var restored = SessionTransitions.Restore(snapshot, [], [item], []);

        Assert.Equal(snapshot.Revision, restored.Revision);

        Assert.Equal(item, Assert.Single(restored.Evidence));

        Assert.Throws<InvalidDataException>(() => SessionTransitions.Restore(snapshot, [], [], []));
    }

    [Fact]
    public void RejectsContradictoryResults()
    {
        Assert.Throws<ArgumentException>(() => new Output("done", OutputKind.Denied, ExitCode: 0));

        Assert.Throws<ArgumentException>(() => new Output("done", TimedOut: true));

        Assert.Throws<ArgumentException>(() => new Output("done", ExitCode: 2));
    }

    [Fact]
    public void OutputExposesOnlyOneDisposition()
    {
        var constructor = Assert.Single(typeof(Output).GetConstructors());

        Assert.Contains(constructor.GetParameters(), p => p.ParameterType == typeof(OutputKind));

        Assert.DoesNotContain(constructor.GetParameters(), p => p.Name is "Failed" or "Denied");
    }

    [Fact]
    public void NoSharedStateSetter()
    {
        var type = typeof(AgentRunner).Assembly.GetType("AgentHarness.Application.SessionCheckpoint")!;

        var property = type.GetProperty("Current", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        Assert.True(property.SetMethod == null || property.SetMethod.IsPrivate);
    }

    [Fact]
    public async Task ReplayedDecisionCannotResolveNextOperation()
    {
        var tools = new RunnerCounter { ThrowAfterEffect = true };

        var store = new RunnerStore();

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(new RunnerLoopModel(), tools, store, protocol, new ContextManager(protocol));

        var first = await runner.RunAsync(new Request("uncertain", "count"));

        var decision = new RecoveryDecision(RecoveryAction.Reconcile, "Only inspected the first operation").For(first, "decision-one");

        var second = await runner.RecoverAsync(first.Request.Id, decision);

        Assert.NotNull(second.Pending);

        await runner.RecoverAsync(first.Request.Id, decision);

        Assert.Equal(2, tools.Count);

        Assert.Single(store.State!.Recoveries);
    }

    [Fact]
    public void NoCompletionWhilePendingAndNoWorkAfterClosure()
    {
        var state = new State(new("t", "test"), "", "", [], [], new());

        var start = new ActionBegan(new("edit"), new("id", ToolEffect.Write, "file", null, "Write"), "edit", 1);

        var active = SessionTransitions.Apply(state, start);

        Assert.Throws<InvalidOperationException>(() => SessionTransitions.Apply(active, start));

        Assert.Throws<InvalidOperationException>(() => SessionTransitions.Apply(active, new AnswerSubmitted("done")));

        var done = SessionTransitions.Apply(state, new AnswerSubmitted("Done"));

        var closed = SessionTransitions.Apply(done, new RunFinished(Reason.Completed, 0));

        Assert.Throws<InvalidOperationException>(() => SessionTransitions.Apply(closed, new RunContinued()));
    }

    [Fact]
    public async Task ExtensionIsAppliedOnlyOnce()
    {
        var tools = new RunnerCounter();

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(new RunnerLoopModel(), tools, new RunnerStore(), protocol, new ContextManager(protocol));

        var stopped = await runner.RunAsync(new("budget", "count", new(Turns: 1)));

        var decision = new RecoveryDecision(RecoveryAction.Extend, Turns: 1).For(stopped, "budget-1");

        var current = await runner.RecoverAsync("budget", decision);

        var repeated = await runner.RecoverAsync("budget", decision);

        Assert.Equal(current.Revision, repeated.Revision);

        Assert.Equal(2, repeated.Request.Limits!.Turns);

        var stale = decision.For(stopped, "another");

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RecoverAsync("budget", stale));
    }

    [Fact]
    public void InvalidFactsCannotRewriteWork()
    {
        var state = new State(new("t", "test"), "", "", [], [], new(Turns: 4));

        Assert.Throws<InvalidOperationException>(() => SessionTransitions.Apply(state, new UsageReported(new())));

        var blocked = SessionTransitions.Apply(state, new WorkBlocked("waiting"));

        Assert.Throws<InvalidOperationException>(() => SessionTransitions.Apply(blocked, new AnswerSubmitted("ok")));

        var done = SessionTransitions.Apply(state, new AnswerSubmitted("ok"));

        var end = new RunFinished(Reason.Completed, 0);

        var closed = SessionTransitions.Apply(done, end);

        Assert.Same(closed, SessionTransitions.Apply(closed, end));
    }

    [Fact]
    public void ObservationsMustMatchPendingIntent()
    {
        var state = new State(new("t", "test"), "", "", [], [], new());

        var start = new ActionBegan(new("edit"), new("id", ToolEffect.Write, "file", null, "Write"), "edit", 1);

        var active = SessionTransitions.Apply(state, start);

        var receipt = new Evidence(0, "edit", ToolEffect.Command, "check", ToolResultCode.Success, 0, null, DateTimeOffset.UnixEpoch)
        {
            OperationId = "id",
            Invocation = start.Call,
            Capability = "Write"
        };

        var observation = new ActionObserved(receipt, new("assistant", "edit"), new("user", "done"), [], 0, "", false);

        Assert.Throws<InvalidOperationException>(() => SessionTransitions.Apply(active, observation));

        var denied = receipt with
        {
            Denied = true,
            Resource = "file",
            Effect = ToolEffect.Write
        };

        Assert.Throws<InvalidOperationException>(() => SessionTransitions.Apply(active, observation with
        {
            Observation = denied
        }));
    }

    [Fact]
    public void ResumeReappliesTighterHostAndAllowsOnlyMatchingRecovery()
    {
        var host = new Limits(Turns: 10, Output: 400);

        var state = SessionTransitions.Start(new("t", "test", host), "", "", null, host);

        var resumed = SessionTransitions.Apply(state, new RunContinued(new(Turns: 1, Output: 100)));

        Assert.Equal(1, resumed.Request.Limits!.Turns);

        Assert.Equal(100, resumed.Request.Limits.Output);

        var start = new ActionBegan(new("edit"), new("id", ToolEffect.Write, "file", null, "Write"), "edit", 1);

        var pending = SessionTransitions.Apply(resumed, start);

        Assert.DoesNotContain(RecoveryAction.Retry, pending.AllowedRecovery);

        Assert.Contains(RecoveryAction.Reconcile, pending.AllowedRecovery);

        Assert.DoesNotContain(RecoveryAction.Extend, pending.AllowedRecovery);
    }

    [Fact]
    public void WorkRequiresSettlementAndSettlementRequiresAReservation()
    {
        var state = SessionTransitions.Start(new("agent", "test"), "", "", null);

        var reserve = SessionTransitions.Apply(state, new UsageReserved(new(ModelCalls: 1)));

        var start = new ActionBegan(new("edit"), new("id", ToolEffect.Write, "file", null, "Write"), "edit", 1);

        Assert.Throws<InvalidOperationException>(() => SessionTransitions.Apply(state, new UsageReported(new(InputTokens: 25))));

        Assert.Throws<InvalidOperationException>(() => SessionTransitions.Apply(reserve, start));

        Assert.Throws<InvalidOperationException>(() => SessionTransitions.Apply(reserve, new AnswerSubmitted("done")));
    }

    [Theory]
    [InlineData(ToolResultCode.Unknown, null)]
    [InlineData(ToolResultCode.Timeout, null)]
    [InlineData(ToolResultCode.Failure, 0)]
    public void UncertainObservationsNeverSettleAWrite(ToolResultCode code, int? exit)
    {
        var state = SessionTransitions.Start(new("agent", "test"), "", "", null);

        var start = new ActionBegan(new("edit"), new("id", ToolEffect.Write, "file", null, "Write"), "edit", 1);

        var pending = SessionTransitions.Apply(state, start);

        var item = new Evidence(0, "edit", ToolEffect.Write, "file", code, exit, null, DateTimeOffset.UnixEpoch)
        {
            OperationId = "id",
            Invocation = start.Call,
            Capability = "Write"
        };

        var result = new ActionObserved(item, new("assistant", "edit"), new("user", "done"), [], 0, "", false);

        Assert.Throws<InvalidOperationException>(() => SessionTransitions.Apply(pending, result));
    }

    [Fact]
    public void StoredOutcomeMustMatchPendingWorkAndCommandCapability()
    {
        var state = SessionTransitions.Start(new("agent", "test"), "", "", null);

        var start = new ActionBegan(new("edit"), new("id", ToolEffect.Write, "file", null, "Write"), "edit", 1);

        var pending = SessionTransitions.Apply(state, start) with
        {
            Stop = Reason.Cancelled,
            Outcome = TaskOutcome.Answered
        };

        Assert.Throws<InvalidDataException>(() => EvidenceRules.ValidateStored(pending));

        var item = new Evidence(1, "edit", ToolEffect.Command, "test", ToolResultCode.Success, 0, null, DateTimeOffset.UnixEpoch)
        {
            OperationId = "id",
            Invocation = start.Call,
            Capability = "Write",
            Revision = 1
        };

        var invalid = state with
        {
            Revision = 1,
            Evidence = [item],
            Metrics = new(Actions: 1)
        };

        Assert.Throws<InvalidDataException>(() => EvidenceRules.ValidateStored(invalid));
    }
}
