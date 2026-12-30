using AgentHarness.Protocol;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Application;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class OptionalDiscoveryTests
{
    [Fact]
    public async Task DiscoveryDoesNotHideEnabledChangesBehindPlanning()
    {
        var model = new ScenarioModel(new(Call: new("search_tools", """{"query":"write file"}""")), new("answer"));

        var tools = new RunnerCounter
        {
            Tools = [new("save_notes", "change", Initial: true, Effect: ToolEffect.Write),
                new("search_tools", "discover", Initial: true, Effect: ToolEffect.Inspect)
                {
                    Registration = new(Purpose: ToolPurpose.Discover)
                }]
        };

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

        await runner.RunAsync(new("discover", "Save notes")
        {
            Planning = PlanningMode.BeforeWork
        });

        foreach (var input in model.Inputs)
        {
            var create = Assert.Single(input.Tools, tool => tool.Name == "create_plan");

            Assert.Contains("save_notes", create.Description);

            Assert.DoesNotContain(input.Tools, tool => tool.Name == "save_notes");

            Assert.DoesNotContain("run_command", input.Messages[0].Text);
        }

        Assert.Contains("create_plan", model.Inputs[1].Messages[^1].Text);
    }

    [Theory]
    [InlineData(PlanningMode.None)]
    [InlineData(PlanningMode.Required)]
    [InlineData(PlanningMode.BeforeWork)]
    public async Task OptionalToolsCanBeDiscoveredBeforeAnyCoreCall(PlanningMode planning)
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            var policy = new Policy(root, new(Profile.Project), (_, _) => ValueTask.FromResult(true));

            var tools = new Toolbox(root, new Skills([]), policy);

            var model = new OptionalDiscoveryModel();

            var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

            var state = await runner.RunAsync(new("optional", "Inspect the skill.", new(Turns: 2))
            {
                Planning = planning
            });

            Assert.Equal(Reason.TurnLimit, state.Stop);

            Assert.Contains(model.Inputs[0].Tools, t => t.Name == "search_tools");

            Assert.Contains(model.Inputs[1].Tools, t => t.Name == "search_skills");

            Assert.Equal(0, state.Metrics.Denials);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
