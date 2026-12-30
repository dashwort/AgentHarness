using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Protocol;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class UntrustedContextTests
{
    [Fact]
    public void SmallContextRetainsDistinctObservationsWithoutAPlan()
    {
        var manager = new ContextManager(new JsonModelProtocol());

        var state = SessionTransitions.Start(new("small", "Compare file contents"), "", "", null);

        var baseSize = manager.Build(state, [], 1800).Tokens;

        Tool tool = new("inspect", new string('x', (1180 - baseSize) * 3));

        var history = new List<Message>();

        foreach (var path in new[] { "north", "south", "east" })
        {
            history.Add(new("assistant", Wire.Encode(new Call("inspect", Wire.Encode(new
            {
                path
            })))));

            history.Add(new("user", "inspect ok: marker-" + path)
            {
                Receipt = new("inspect", ToolResultCode.Success)
            });
        }

        var frame = manager.Build(state with
        {
            History = [.. history]
        }, [tool], 1800);

        Assert.True(frame.Compacted);

        Assert.DoesNotContain("marker-", frame.Input.Messages[0].Text);

        foreach (var path in new[] { "north", "south", "east" })
        {
            Assert.Contains(frame.Input.Messages, m => m.Role == "user" && m.Text.Contains("marker-" + path));
        }

        Assert.True(frame.Input.MaxOutput >= 128);

        Assert.True(frame.Tokens + frame.Input.MaxOutput <= 1800);
    }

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
