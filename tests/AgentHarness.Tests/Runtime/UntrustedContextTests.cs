using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Protocol;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class UntrustedContextTests
{
    [Theory]
    [InlineData(2048)]
    [InlineData(18000)]
    public void SystemGuidanceExcludesRawData(int budget)
    {
        var input = Build(budget);

        Assert.Equal(budget == 2048, input.Compacted);

        var messages = input.Input.Messages;

        Assert.DoesNotContain("marker", messages[0].Text);

        Assert.Contains(messages, message => message.Role != "system" && message.Text.Contains("failure-marker"));

        Assert.Contains(messages, message => message.Role != "system" && message.Text.Contains("plan-marker"));
    }

    internal static Context Build(int budget)
    {
        Message action = new("assistant", Wire.Encode(new Call("inspect", """{"path":"x"}""")));

        Message error = new("user", "inspect failed: failure-marker " + new string('x', 9500))
        {
            Receipt = new("inspect", ToolResultCode.Failure)
        };

        var state = new State(new("probe", "Inspect"), "workspace", "model", [action, error], [], new(),
            Decisions: "decision-marker", Unresolved: "resolution-marker")
        {
            Plan = new TaskPlan(["plan-marker"])
        };

        var context = new ContextManager(new JsonModelProtocol()).Build(state, [], budget);

        return context;
    }
}
