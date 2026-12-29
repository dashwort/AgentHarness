using System.Collections.Immutable;
using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class TaskToolsTests
{
    [Theory]
    [InlineData(Profile.ReadOnly, false)]
    [InlineData(Profile.Project, true)]
    public async Task TaskFilesRespectWorkspacePermissions(Profile profile, bool allowed)
    {
        string root = Directory.CreateTempSubdirectory("agent-tools-").FullName;

        try
        {
            string workspace = Directory.CreateDirectory(Path.Combine(root, "workspace")).FullName;

            var extensions = new SessionExtensions(Path.Combine(root, "session"), false);

            var policy = new Policy(workspace, new(profile));

            var tools = new Toolbox(workspace, new Skills([]), policy);

            var task = new TaskTools(tools, policy, extensions);

            Assert.True(task.Tools.Single(t => t.Name == BuiltinToolNames.SearchContent).Initial);

            Assert.Equal(allowed, task.Tools.Any(t => t.Name == BuiltinToolNames.EditFile && t.Initial));

            var write = new Call(TaskToolNames.Write, Wire.Encode(new
            {
                path = "instructions.md",
                content = "Check inputs."
            }));

            var output = await task.ExecuteAsync(write, default);

            Assert.Equal(allowed, !output.Failed);

            Assert.False(File.Exists(Path.Combine(workspace, "instructions.md")));

            if (allowed)
            {
                _ = new SessionExtensions(Path.Combine(root, "session"), true);

                var context = new TaskContext(new ContextManager(), extensions);

                var state = new State(new("one", "test"), policy.Summary, "recorded", [], [], new());

                var frame = context.Build(state, ImmutableArray<Tool>.Empty, 8192);

                Assert.Contains(frame.Input.Messages, m => m.Text.Contains("Check inputs."));
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
