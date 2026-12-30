using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using AgentHarness.Protocol;
using AgentHarness.Tests.Models;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class CatalogEvictionTests
{
    [Fact]
    public async Task EvictedToolsRemainDiscoverableWithoutCallingTheHandler()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var policy = new Policy(root.FullName, new(Profile.FullAccess));

            var names = Enumerable.Range(0, 11).Select(index => $"topic{index}").ToArray();

            var catalog = names.Select(name => new HostTool(new(name, "optional"),
                (_, _) => throw new InvalidOperationException(), AllowInFullAccess: true));

            var tools = new Toolbox(root.FullName, new Skills([]), policy, catalog);

            Delta[] replies = [.. names.Select(Search), Search(names[0]), new("done")];

            var model = RecordedResponses.From(replies);

            var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

            var state = await runner.RunAsync(new("search", "Find catalog entries"));

            Assert.Equal(Reason.Completed, state.Stop);

            Assert.Equal(12, state.Metrics.Actions);

            Assert.Equal(names[0], state.Discovered[^1]);

            Assert.DoesNotContain(names[1], state.Discovered);

            Assert.All(state.Evidence, item => Assert.Equal(ToolResultCode.Success, item.Result));
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static Delta Search(string query)
    {
        var result = new Delta(Call: new("search_tools", Wire.Encode(new
        {
            query
        })));

        return result;
    }
}
