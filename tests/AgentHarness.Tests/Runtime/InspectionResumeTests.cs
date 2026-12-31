using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class InspectionResumeTests
{
    [Theory]
    [InlineData(ToolEffect.Inspect, true)]
    [InlineData(ToolEffect.Unknown, false)]
    [InlineData(ToolEffect.Command, false)]
    [InlineData(ToolEffect.Write, false)]
    public void RequiresConfirmedInspectionAndNoPendingWork(ToolEffect effect, bool expected)
    {
        var state = new State(new("run", "audit"), "read", "example", [], [], new(), Stop: Reason.Cancelled);

        Assert.False(state.CanResumeWithoutReview);

        var observed = state with
        {
            Evidence = [new(1, "tool", effect, ".", ToolResultCode.Success, null, null, DateTimeOffset.UtcNow)]
        };

        Assert.Equal(expected, observed.CanResumeWithoutReview);

        var pending = observed with
        {
            Pending = new("tool")
        };

        Assert.False(pending.CanResumeWithoutReview);
    }
}
