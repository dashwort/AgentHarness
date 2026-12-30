using AgentHarness.Domain;
using AgentHarness.Composition;
using AgentHarness.Protocol;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class RecoveryRegressionTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    private RuntimeOptions Settings => new(_root.CreateSubdirectory("work").FullName,
        _root.CreateSubdirectory("state").FullName, new(Profile.Project), new(), [])
    {
        Confirm = (_, _) => ValueTask.FromResult(true)
    };

    public void Dispose()
    {
        _root.Delete(true);
    }

    [Theory]
    [InlineData(PlanningMode.None)]
    [InlineData(PlanningMode.Required)]
    [InlineData(PlanningMode.BeforeWork)]
    public async Task EstimateIncludesActualPlanningTools(PlanningMode mode)
    {
        var options = Settings with
        {
            Limits = new(Turns: 1, Output: 100)
        };

        var request = new Request("estimate", "Inspect")
        {
            Planning = mode
        };

        var model = new ScenarioModel(new Delta("ok"));

        await using var session = await new RuntimeFactory(options).ComposeAsync(request.Id, model, default);

        int estimate = session.InitialTokens(request, "fixture");

        var actual = await session.Runner.RunAsync(request);

        Assert.Equal(actual.Metrics.PeakContext, estimate);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void RejectsInconsistentFullAccess(bool files, bool commands, bool review)
    {
        var options = Settings with
        {
            Permissions = new(Profile.FullAccess, files, commands, review)
        };

        Assert.Throws<ArgumentException>(() => new RuntimeFactory(options));
    }

    [Fact]
    public async Task DisabledFilesCannotSupplyWorkspaceContext()
    {
        var options = Settings with
        {
            Permissions = new(Filesystem: false)
        };

        File.WriteAllText(Path.Combine(options.Workspace, "AGENTS.md"), "private-marker");

        var model = new ScenarioModel(new Delta("OK"));

        await using var session = await new RuntimeFactory(options).ComposeAsync("context", model, default);

        await session.Runner.RunAsync(new("context", "Hello"));

        Assert.DoesNotContain(model.Inputs.Single().Messages, item => item.Text.Contains("private-marker"));
    }

    [Fact]
    public async Task FileReviewDenialStopsAndCanBeUnblocked()
    {
        var options = Settings with
        {
            Permissions = new(Profile.Project, ReviewFiles: true),
            Confirm = (_, _) => ValueTask.FromResult(false)
        };

        var model = new ScenarioModel(new(Call: new("write_file", """{"path":"x","content":"one"}""")), new("done"));

        await using var session = await new RuntimeFactory(options).ComposeAsync("denied", model, default);

        var denied = await session.Runner.RunAsync(new("denied", "Create"));

        Assert.Equal(Reason.ActionDenied, denied.Stop);

        Assert.Single(model.Inputs);

        var result = await session.Runner.RecoverAsync("denied", new RecoveryDecision(RecoveryAction.Unblock, "Reviewed").For(denied, "allow"));

        Assert.Equal(Reason.Completed, result.Stop);
    }

    [Fact]
    public async Task TimeoutLeavesOneEffectPending()
    {
        bool windows = OperatingSystem.IsWindows();

        var command = windows ? "Add-Content marker one; Start-Sleep 6" : "echo one >> marker; sleep 6";

        var action = new Delta(Call: new("run_command", Wire.Encode(new
        {
            command
        })));

        var model = new ScenarioModel(action, action, new("done"));

        var options = Settings with
        {
            CommandSeconds = 2
        };

        await using var session = await new RuntimeFactory(options).ComposeAsync("timeout", model, default);

        var result = await session.Runner.RunAsync(new("timeout", "Write once"));

        Assert.Equal(Reason.AmbiguousAction, result.Stop);

        Assert.NotNull(result.Pending);

        Assert.Single(File.ReadAllLines(Path.Combine(options.Workspace, "marker")));

        Assert.Equal(Reason.AmbiguousAction, (await session.Runner.ResumeAsync("timeout")).Stop);

        Assert.Single(model.Inputs);
    }

    [Fact]
    public async Task ContinuingAfterExternalEditExpiresCheck()
    {
        bool windows = OperatingSystem.IsWindows();

        var command = windows ? "if (!(Test-Path marker)) { exit 1 }" : "test -e marker";

        var model = new ScenarioModel(new(Call: new("run_command", Wire.Encode(new
        {
            command
        }))), new("done"));

        var options = Settings;

        var path = Path.Combine(options.Workspace, "marker");

        File.WriteAllText(path, "old");

        await using var session = await new RuntimeFactory(options).ComposeAsync("check", model, default);

        var request = new Request("check", "Check", new(Turns: 1))
        {
            Requirements = [new(command)]
        };

        var stopped = await session.Runner.RunAsync(request);

        Assert.Empty(CompletionEvaluator.Outstanding(stopped));

        File.Delete(path);

        var result = await session.Runner.RecoverAsync("check", new RecoveryDecision(RecoveryAction.Extend, Turns: 1).For(stopped, "continue"));

        Assert.Equal(TaskOutcome.Partial, result.Outcome);

        Assert.Single(result.Evidence);

        Assert.Single(CompletionEvaluator.Outstanding(result));
    }
}
