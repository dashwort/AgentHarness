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
