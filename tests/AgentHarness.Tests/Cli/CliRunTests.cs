using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Cli.Hosting;
using AgentHarness.Core.Domain;
using AgentHarness.Tests.Models;
using Xunit;

namespace AgentHarness.Tests.Cli;

public class CliRunTests
{
    [Fact]
    public async Task DirectAnswerCompletesWithoutRequiringAPlan()
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            string workspace = Directory.CreateDirectory(Path.Combine(root, "workspace")).FullName;

            string home = Directory.CreateDirectory(Path.Combine(root, "state")).FullName;

            var options = new Dictionary<string, string>
            {
                ["id"] = "direct"
            };

            var cli = new CliWorkspace(options, ["run", "Say ready"]);

            var model = RecordedResponses.From([new("READY"), new("READY")]);

            int code = await cli.RunWorkspace(workspace, home, new Skills([]), model, new Limits(), default);

            var state = await new Sessions(Path.Combine(home, "sessions")).LoadAsync("direct", default);

            Assert.Equal(0, code);

            Assert.Equal(Reason.Completed, state!.Stop);

            Assert.Equal("READY", state.Answer);

            Assert.Null(state.Plan);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}

