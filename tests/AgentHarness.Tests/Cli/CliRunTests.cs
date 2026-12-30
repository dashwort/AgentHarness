using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Cli.Hosting;
using AgentHarness.Cli.Configuration;
using AgentHarness.Composition;
using AgentHarness.Domain;
using AgentHarness.Tests.Models;
using Xunit;

namespace AgentHarness.Tests.Cli;

public class CliRunTests
{
    [Fact]
    public async Task RejectSessionMismatchBeforeWritingState()
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            string workspace = Directory.CreateDirectory(Path.Combine(root, "workspace")).FullName;

            string home = Directory.CreateDirectory(Path.Combine(root, "state")).FullName;

            var factory = new RuntimeFactory(new(workspace, home, new(), new(), []));

            await using var session = await factory.ComposeAsync("first", RecordedResponses.From([new("ready")]), default);

            var runner = session.Runner;

            await Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(new("other", "test")));

            await Assert.ThrowsAsync<ArgumentException>(() => runner.ResumeAsync("other"));

            Assert.False(Directory.Exists(Path.Combine(home, "runs", "other")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task ClaimWithoutCommandEvidenceCannotPassRequiredCheck()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            string workspace = root.CreateSubdirectory("workspace").FullName;

            string home = root.CreateSubdirectory("state").FullName;

            var cli = new CliWorkspace(new()
            {
                ["check"] = "dotnet test"
            }, ["run", "Run tests"]);

            var model = RecordedResponses.From([new("All tests passed.")]);

            int code = await cli.RunWorkspace(workspace, home, [], model, new Limits(), default);

            Assert.NotEqual(0, code);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task MissingCheckCanBeCompletedByExplicitResume()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            string workspace = root.CreateSubdirectory("workspace").FullName;

            string home = root.CreateSubdirectory("state").FullName;

            var run = new CliWorkspace(new()
            {
                ["id"] = "checks",
                ["access"] = "FullAccess",
                ["check"] = "echo ok"
            }, ["run", "Verify"]);

            var model = new Runtime.ScenarioModel(new("done"), new(Call: new("run_command", """{"command":"echo ok"}""")), new("verified"));

            Assert.Equal(1, await run.RunWorkspace(workspace, home, [], model, new(), default));

            var resume = new CliWorkspace(new()
            {
                ["access"] = "FullAccess"
            }, ["resume", "checks"]);

            Assert.Equal(0, await resume.RunWorkspace(workspace, home, [], model, new(), default));

            var summary = await new SessionArchive(home).InspectAsync("checks");

            Assert.Equal(TaskOutcome.Verified, summary.Outcome);

            Assert.False(summary.CanResume);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task ExtendTurnBudgetWithoutResettingHistory()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var workspace = root.CreateSubdirectory("work").FullName;

            var home = root.CreateSubdirectory("state").FullName;

            var model = RecordedResponses.From([new("finished")]);

            var cli = new CliWorkspace(new()
            {
                ["id"] = "task"
            }, ["run", "reply"]);

            Assert.Equal(1, await cli.RunWorkspace(workspace, home, [], model, new(Turns: 0), default));

            Assert.Throws<ArgumentException>(() => Options.Parse(["resume", "task", "--add-turns", "1"]));

            var saved = await new Sessions(Path.Combine(home, "runs")).LoadAsync("task", default);

            var (options, words) = Options.Parse(["resume", "task", "--add-turns", "1",
                "--revision", saved!.Revision.ToString(), "--decision", "operator-one"]);

            var resume = new CliWorkspace(options, words);

            Assert.Equal(0, await resume.RunWorkspace(workspace, home, [], model, new(), default));

            var state = await new Sessions(Path.Combine(home, "runs")).LoadAsync("task", default);

            Assert.Equal(1, state!.Request.Limits!.Turns);

            Assert.Equal("finished", state.Answer);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task InjectedSkillCatalogProtectsItsOwnRoots()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var workspace = root.CreateSubdirectory("workspace");

            var catalog = RuntimeFactory.CreateSkills([workspace.CreateSubdirectory("skills").FullName]);

            var runtime = new RuntimeOptions(workspace.FullName, root.CreateSubdirectory("home").FullName, new(Profile.Project), new(), []);

            var call = new Call("write_file", """{"path":"skills/untrusted","content":"test"}""");

            var model = RecordedResponses.From([new(Call: call), new("done")]);

            await using var session = await new RuntimeFactory(runtime, catalog).ComposeAsync("safe", model, default);

            var state = await session.Runner.RunAsync(new("safe", "save"));

            Assert.Equal(1, state.Metrics.Denials);

            Assert.False(File.Exists(Path.Combine(workspace.FullName, "skills", "untrusted")));
        }
        finally
        {
            root.Delete(true);
        }
    }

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

            int code = await cli.RunWorkspace(workspace, home, [], model, new Limits(), default);

            var state = await new Sessions(Path.Combine(home, "runs")).LoadAsync("direct", default);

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
