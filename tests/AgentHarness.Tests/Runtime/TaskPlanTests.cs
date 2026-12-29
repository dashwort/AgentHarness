using AgentHarness.Protocol;
using AgentHarness.Application;
using AgentHarness.Domain;
using System.Text.Json;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class TaskPlanTests
{
    private static readonly Call Done = new("complete_step");

    [Fact]
    public void RejectObsoletePlanShape()
    {
        const string json = """{"steps":[{"description":"Edit","status":"completed"}]}""";

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<TaskPlan>(json, Wire.Json));

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<TaskPlan>(json.Replace("completed", "unknown"), Wire.Json));
    }

    [Fact]
    public void DuplicateCompletionCannotAdvanceTheNextStep()
    {
        var plan = TaskPlans.Apply(new JsonModelProtocol(), TaskPlans.Create(), 0, new("create_plan", """{"steps":["A","B"]}"""));

        var next = TaskPlans.Apply(new JsonModelProtocol(), plan, 0, Done);

        Assert.Throws<ArgumentException>(() => TaskPlans.Apply(new JsonModelProtocol(), next, 0, Done));

        Assert.True(TaskPlans.Apply(new JsonModelProtocol(), next, 1, Done).Reviewing);
    }

    [Fact]
    public void AmendmentsPreserveCompletedWorkAndRejectNoOps()
    {
        var plan = new TaskPlan(["A", "B"], 1);

        var amend = new Call("amend_plan", """{"steps":["C","D"]}""");

        var next = TaskPlans.Apply(new JsonModelProtocol(), plan, 1, amend);

        Assert.Equal(["A", "C", "D"], next.Items);

        Assert.Equal(1, next.Cursor);

        Assert.Throws<ArgumentException>(() => TaskPlans.Apply(new JsonModelProtocol(), next, 1, amend));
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

            Assert.Throws<ArgumentException>(() => TaskPlans.Apply(new JsonModelProtocol(), TaskPlans.Create(), 0, new("create_plan", input)));
        }
    }

    [Fact]
    public void RecoverySurvivesCheckpoint()
    {
        var plan = new TaskPlan(["Fix"], 1);

        Call amend = new("amend_plan", """{"steps":["Test"]}""");

        var next = TaskPlans.Apply(new JsonModelProtocol(), plan, 1, amend);

        var restored = JsonSerializer.Deserialize<TaskPlan>(Wire.Encode(next), Wire.Json)!;

        Assert.True(restored.Recovered);

        var finished = TaskPlans.Apply(new JsonModelProtocol(), restored, 1, Done);

        Assert.Throws<ArgumentException>(() => TaskPlans.Apply(new JsonModelProtocol(), finished, 2, amend));
    }
}
