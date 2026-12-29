using AgentHarness.Protocol;
using AgentHarness.Tests.Models;
using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Application;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Security;

public sealed class SafetyTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory().FullName;

    [Fact]
    public async Task RejectsInvalidEnumAndWorkspaceLinks()
    {
        Assert.Throws<ArgumentException>(() => new Policy(_root, new((Profile)999)));

        var directory = Directory.CreateDirectory(Path.Combine(_root, "sub"));

        var link = Path.Combine(_root, "agent-link");

        if (OperatingSystem.IsWindows())
        {
            var junction = await Processes.Run(_root, "pwsh.exe", ["-NoProfile", "-Command",
                "New-Item -ItemType Junction -Path ./agent-link -Target (Resolve-Path ./sub).Path"], 10, default);

            Assert.False(junction.Failed, junction.Text);
        }
        else
        {
            Directory.CreateSymbolicLink(link, directory.FullName);
        }

        try
        {
            Assert.NotNull(new DirectoryInfo(link).LinkTarget);

            var policy = new Policy(_root, new(Profile.Project));

            Assert.False(await policy.AllowAsync(new(BuiltinToolNames.ReadFile, """{"path":"agent-link/file"}"""), default));
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public async Task MissingProcessIsStructuredFailure()
    {
        var result = await Processes.Run(_root, "missing-" + Guid.NewGuid(), [], 1, default);

        Assert.True(result.Failed);

        Assert.NotEmpty(result.Stderr!);
    }

    [Fact]
    public async Task PromptsOnlyWhenFileReviewIsEnabled()
    {
        foreach (var review in new[] { true, false })
        {
            int prompts = 0;

            var policy = new Policy(_root, new(Profile.Project, ReviewFiles: review), (_, _) =>
            {
                prompts++;

                ValueTask<bool> allowed = ValueTask.FromResult(true);

                return allowed;
            });

            var tools = new Toolbox(_root, new Skills([]), policy);

            var sessions = new Sessions(_root);

            Delta ToolRequest(string name, object args)
            {
                Delta returnValue = new(Call: new(name, Wire.Encode(args)));

                return returnValue;
            }

            var provider = RecordedResponses.From([ToolRequest(BuiltinToolNames.SearchTools, new { query = BuiltinToolNames.WriteFile }),
                ToolRequest(BuiltinToolNames.WriteFile, new { path = "result", content = "test" }), new("done")]);

            var runner = new AgentRunner(provider, tools, sessions, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

            var state = await runner.RunAsync(new(review.ToString(), "save"), default);

            Assert.Equal(Reason.Completed, state.Stop);

            Assert.Equal(review ? 1 : 0, prompts);

            Assert.Equal("test", File.ReadAllText(Path.Combine(_root, "result")));
        }
    }

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }
}
