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
    public async Task OptionalToolsCanBeDiscoveredAfterTheFirstCoreCall()
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "hello");

            var policy = new Policy(root, new(Profile.Project), (_, _) => ValueTask.FromResult(true));

            var tools = new Toolbox(root, new Skills([]), policy);

            var model = new OptionalDiscoveryModel();

            var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

            var state = await runner.RunAsync(new("optional", "Inspect the file."));

            Assert.Equal(Reason.Completed, state.Stop);

            Assert.DoesNotContain(model.Inputs[0].Tools, t => t.Name == "search_tools");

            Assert.Contains(model.Inputs[1].Tools, t => t.Name == "search_tools");

            Assert.Contains(model.Inputs[2].Tools, t => t.Name == "search_skills");

            Assert.Equal(0, state.Metrics.Denials);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
