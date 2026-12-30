using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class VerificationTests
{
    private static readonly Request Request = new("proof", "Verify")
    {
        Requirements = [new("dotnet test")]
    };

    private static readonly Evidence Success = new(1, "host", ToolEffect.Command, "dotnet test",
        ToolResultCode.Success, 0, null, DateTimeOffset.UnixEpoch)
    {
        Capability = nameof(ToolPurpose.Execute)
    };

    [Theory]
    [InlineData(ToolEffect.Write, TaskOutcome.Partial)]
    [InlineData(ToolEffect.Unknown, TaskOutcome.Partial)]
    [InlineData(ToolEffect.Inspect, TaskOutcome.Verified)]
    public void SubsequentActionsAffectFreshness(ToolEffect effect, TaskOutcome expected)
    {
        var other = Success with
        {
            Effect = effect,
            Resource = "a.cs",
            Action = 2
        };

        var state = new State(Request, "", "", [], [], new())
        {
            Evidence = [Success, other]
        };

        Assert.Equal(expected, CompletionEvaluator.Evaluate(state, Reason.Completed));
    }

    [Fact]
    public void AmbiguousWriteInvalidatesProofAndConsumesItsAction()
    {
        var state = new State(Request, "", "", [], [], new(Actions: 1), new("write_file"))
        {
            Evidence = [Success],
            PendingOperation = new("write", ToolEffect.Write, null, null, "Write")
        };

        var decision = new RecoveryDecision(RecoveryAction.Reconcile, "I inspected the file.").For(state, "one");

        var recovered = SessionTransitions.Apply(state, new RecoveryRequested(decision, DateTimeOffset.UnixEpoch));

        Assert.Equal(TaskOutcome.Partial, CompletionEvaluator.Evaluate(recovered, Reason.Completed));

        Assert.Equal(2, recovered.Metrics.Actions);

        Assert.Equal("write_file", recovered.Evidence.Last().Tool);
    }

    [Fact]
    public void ResolvedDenialDoesNotPreventLaterSuccess()
    {
        var state = new State(Request, "", "", [], [], new(Denials: 1), Stop: Reason.ActionDenied);

        var decision = new RecoveryDecision(RecoveryAction.Unblock, "Ready to review again.").For(state, "two");

        var resumed = SessionTransitions.Apply(state, new RecoveryRequested(decision, DateTimeOffset.UnixEpoch));

        var completed = resumed with
        {
            Evidence = [Success]
        };

        Assert.Equal(TaskOutcome.Verified, CompletionEvaluator.Evaluate(completed, Reason.Completed));

        Assert.Equal(1, resumed.Metrics.Denials);
    }

    [Fact]
    public void CheckDoesNotHideDeniedWork()
    {
        var state = new State(Request, "", "", [], [], new(Denials: 1))
        {
            Evidence = [Success]
        };

        Assert.Equal(TaskOutcome.Blocked, CompletionEvaluator.Evaluate(state, Reason.Completed));
    }

    [Theory]
    [InlineData("dotnet test", 0, TaskOutcome.Verified)]
    [InlineData("dotnet test", 1, TaskOutcome.Failed)]
    [InlineData("dotnet test", null, TaskOutcome.Failed)]
    [InlineData("echo dotnet test", 0, TaskOutcome.Partial)]
    public void RequiresExactCommandAndObservedExit(string command, int? exitCode, TaskOutcome expected)
    {
        var evidence = Success with
        {
            Resource = command,
            ExitCode = exitCode
        };

        var state = new State(Request, "", "", [], [], new())
        {
            Evidence = [evidence]
        };

        Assert.Equal(expected, CompletionEvaluator.Evaluate(state, Reason.Completed));
    }
}
