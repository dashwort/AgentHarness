using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using AgentHarness.Tests.Models;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class ResumePermissionTests
{
    [Fact]
    public async Task ChangedSelectionRejectsResumeAndPendingActionTakesPriority()
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            var policy = new Policy(root, new(Profile.Project), (_, _) => ValueTask.FromResult(true));

            var first = new Toolbox(root, new Skills([]), policy, enabledTools: ["read_file"]);

            var second = new Toolbox(root, new Skills([]), policy, enabledTools: ["write_file"]);

            var store = new RunnerStore();

            var model = RecordedResponses.From([new("done")]);

            var runner = new AgentRunner(model, first, first, policy, store, new ContextManager());

            var state = await runner.RunAsync(new("resume", "inspect"));

            store.State = state with
            {
                Stop = Reason.TurnLimit
            };

            var changed = new AgentRunner(model, second, second, policy, store, new ContextManager());

            Assert.Equal(Reason.ConfigurationChanged, (await changed.ResumeAsync("resume")).Stop);

            store.State = store.State with
            {
                Pending = new("write_file")
            };

            Assert.Equal(Reason.AmbiguousAction, (await changed.ResumeAsync("resume")).Stop);

            Assert.Empty(Directory.GetFileSystemEntries(root));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
