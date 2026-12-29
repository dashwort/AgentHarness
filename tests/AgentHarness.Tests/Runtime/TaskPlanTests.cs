using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using System.Text.Json;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class TaskPlanTests
{
    private static readonly Call Done = new("complete_step");

    [Fact]
    public void LegacyStatusMustBeRecognized()
    {
        const string json = """{"steps":[{"description":"Edit","status":"completed"}]}""";

        Assert.True(JsonSerializer.Deserialize<TaskPlan>(json, Wire.Json)!.Reviewing);

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<TaskPlan>(json.Replace("completed", "unknown"), Wire.Json));
    }

    [Fact]
    public void DuplicateCompletionCannotAdvanceTheNextStep()
    {
        var plan = TaskPlans.Apply(TaskPlans.Create(), 0, new("create_plan", """{"steps":["A","B"]}"""));

        var next = TaskPlans.Apply(plan, 0, Done);

        Assert.Throws<ArgumentException>(() => TaskPlans.Apply(next, 0, Done));

        Assert.True(TaskPlans.Apply(next, 1, Done).Reviewing);
    }

    [Fact]
    public void AmendmentsPreserveCompletedWorkAndRejectNoOps()
    {
        var plan = new TaskPlan(["A", "B"], 1);

        var amend = new Call("amend_plan", """{"steps":["C","D"]}""");

        var next = TaskPlans.Apply(plan, 1, amend);

        Assert.Equal(["A", "C", "D"], next.Items);

        Assert.Equal(1, next.Cursor);

        Assert.Throws<ArgumentException>(() => TaskPlans.Apply(next, 1, amend));
    }

    [Fact]
    public void InvalidStepsCannotReplaceWork()
    {
        foreach (string[] steps in new string[][] { [], [" "], [new string('a', 241)], new string[21] })
        {
            var input = Wire.Encode(new
            {
                steps
            });

            Assert.Throws<ArgumentException>(() => TaskPlans.Apply(TaskPlans.Create(), 0, new("create_plan", input)));
        }
    }

    [Fact]
    public void LegacyChatKeepsCompletedAndBlockedItems()
    {
        const string json = """
            {"Steps":[{"Description":"Check","Status":"Blocked"},{"Description":"Edit","Status":"Completed"}],"Note":"Denied"}
            """;

        var plan = JsonSerializer.Deserialize<TaskPlan>(json, Wire.Json)!;

        Assert.Equal(["Edit", "Check"], plan.Items);

        Assert.Equal(1, plan.Cursor);

        Assert.Equal("Denied", plan.Blocker);
    }

    [Fact]
    public void RecoverySurvivesCheckpoint()
    {
        var plan = new TaskPlan(["Fix"], 1);

        Call amend = new("amend_plan", """{"steps":["Test"]}""");

        var next = TaskPlans.Apply(plan, 1, amend);

        var restored = JsonSerializer.Deserialize<TaskPlan>(Wire.Encode(next), Wire.Json)!;

        Assert.True(restored.Recovered);

        var finished = TaskPlans.Apply(restored, 1, Done);

        Assert.Throws<ArgumentException>(() => TaskPlans.Apply(finished, 2, amend));
    }
}
