using AgentHarness.Protocol;
using AgentHarness.Application;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class RuntimeGuidanceTests
{
    [Fact]
    public void PlanGuidanceAsksForAllOutcomes()
    {
        var state = new State(new("probe", "Fix several files using tests."), "workspace", "model", [], [], new())
        {
            Plan = TaskPlans.Create()
        };

        Tool[] tools = [Registered(BuiltinToolNames.ReadFile, ToolPurpose.Read), Registered(BuiltinToolNames.SearchContent, ToolPurpose.Search)];

        var prompt = new ContextManager(new JsonModelProtocol()).Build(state, [.. tools], 8192).Input.Messages[0].Text;

        Assert.Contains("every requested outcome", prompt);

        var active = state with
        {
            Plan = new TaskPlan(["Inspect"])
        };

        var working = new ContextManager(new JsonModelProtocol()).Build(active, [.. tools], 8192);

        Assert.Contains("read_file to read the matching file", working.Input.Messages[0].Text);
    }

    [Fact]
    public void DescribeRequiredWorkspaceActionsBeforeAnyToolCalls()
    {
        var state = new State(new("probe", "Create a file and read both inputs."), "workspace", "model", [], [], new());

        Tool[] tools = [Registered(BuiltinToolNames.ReadFile, ToolPurpose.Read), Registered(BuiltinToolNames.WriteFile, ToolPurpose.Create)];

        var system = new ContextManager(new JsonModelProtocol()).Build(state, [.. tools], 8192).Input.Messages[0].Text;

        Assert.Contains(BuiltinToolNames.WriteFile, system);

        Assert.Contains("every input", system);

        Assert.Contains("operation order", system);

        Assert.Contains("before replying", system);
    }

    private static Tool Registered(string name, ToolPurpose purpose)
    {
        var tool = new Tool(name, name)
        {
            Registration = new(Purpose: purpose)
        };

        return tool;
    }

    [Fact]
    public void KeepFormatAndActualFileDataClearAfterToolCalls()
    {
        var state = new State(new("probe", "Read value. Return only its colour."), "read", "model",
            [new("assistant", Wire.Encode(new Call(BuiltinToolNames.ReadFile, """{"path":"value"}"""))),
             new("user", "read_file ok: green") { Receipt = new("read_file", ToolResultCode.Success) }], [], new());

        var context = new ContextManager(new JsonModelProtocol()).Build(state, [], 2048);

        Assert.Contains("read_file ok:\ngreen", context.Input.Messages[3].Text);

        Assert.Contains(state.Request.Objective, context.Input.Messages[^1].Text);

        Assert.False(context.Compacted);

        Assert.Equal("read_file ok: green", state.History[^1].Text);
    }

    [Fact]
    public void FailureTextRetainsEmbeddedSuccessMarker()
    {
        var error = new Message("user", "read_file failed: expected ok: green") { Receipt = new("read_file", ToolResultCode.Failure) };

        var state = new State(new("probe", "Read"), "read", "model", [new("assistant", "read"), error], [], new());

        var context = new ContextManager(new JsonModelProtocol()).Build(state, [], 2048);

        Assert.Equal(error.Text, context.Input.Messages[3].Text);
    }

    [Fact]
    public void IdenticalFailureChangesNextPromptWithoutDuplicatingHistory()
    {
        Message action = new("assistant", Wire.Encode(new Call(BuiltinToolNames.ReadFile, """{"path":"lost"}""")));

        Message error = new("user", "read_file failed: File not found.");

        var state = new State(new("probe", "Inspect data."), "read", "model",
            [action, error], [], new(), Repeated: 1);

        var manager = new ContextManager(new JsonModelProtocol());

        var original = manager.Build(state, [], 2048);

        var retry = manager.Build(state with
        {
            History = [action, error, action, error],
            Repeated = 2
        }, [], 2048);

        Assert.NotEqual(original.Input.Messages[0].Text, retry.Input.Messages[0].Text);

        Assert.Single(retry.Input.Messages, m => m.Role == "assistant");

        Assert.True(retry.Compacted);
    }
}
