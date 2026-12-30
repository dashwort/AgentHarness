using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Composition;
using AgentHarness.Domain;
using AgentHarness.Protocol;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class WorkspaceVerificationTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    public void Dispose() => _root.Delete(true);

    private RuntimeOptions Options => new(_root.CreateSubdirectory("project").FullName,
        _root.CreateSubdirectory("state").FullName, new(Profile.FullAccess), new(), []);

    private static Delta Command(string command)
    {
        var request = new Delta(Call: new(BuiltinToolNames.RunCommand, Wire.Encode(new
        {
            command
        })));

        return request;
    }

    [Fact]
    public async Task ChangingDeclaredCommandCannotCertifyItselfOrEarlierChecks()
    {
        bool windows = OperatingSystem.IsWindows();

        string check = windows ? "if (Test-Path marker) {exit 1}" : "test ! -e marker";

        string format = windows ? "Set-Content marker changed" : "echo changed > marker";

        var model = new ScenarioModel(Command(check), Command(format), new("done"));

        await using var runtime = await new RuntimeFactory(Options).ComposeAsync("stale", model, default);

        var result = await runtime.Runner.RunAsync(new("stale", "Verify")
        {
            Requirements = [new(check), new(format)]
        });

        Assert.All(result.Evidence, item => Assert.Equal(0, item.ExitCode));

        Assert.Equal(TaskOutcome.Partial, result.Outcome);

        Assert.Equal(2, CompletionEvaluator.Outstanding(result).Count());
    }

    [Fact]
    public async Task PrivateTaskWriteDoesNotInvalidatePassingCheck()
    {
        var options = Options with
        {
            EnabledTools = [BuiltinToolNames.WriteFile, TaskToolNames.Write, BuiltinToolNames.RunCommand]
        };

        const string check = "echo check";

        var note = new Delta(Call: new(TaskToolNames.Write, """{"path":"note","content":"hello"}"""));

        var model = new ScenarioModel(Command(check), note, new("done"));

        await using var runtime = await new RuntimeFactory(options).ComposeAsync("note", model, default);

        var result = await runtime.Runner.RunAsync(new("note", "Save note")
        {
            Requirements = [new(check)]
        });

        Assert.Equal(ToolResultCode.Success, result.Evidence.Last().Result);

        Assert.Equal(TaskOutcome.Verified, result.Outcome);
    }

    [Theory]
    [InlineData("stable", TaskOutcome.Verified)]
    [InlineData("edit", TaskOutcome.Partial)]
    [InlineData("create", TaskOutcome.Partial)]
    [InlineData("remove", TaskOutcome.Partial)]
    public async Task FinalObservationSeesChangesAndInspectionIsOffline(string change, TaskOutcome expected)
    {
        var options = Options;

        string file = Path.Combine(options.Workspace, "dirty");

        File.WriteAllText(file, "a");

        int results = 0;

        var observer = new ResultObserver(() =>
        {
            if (++results == 2)
            {
                ChangeInput(change, file);
            }
        });

        const string check = "echo check";

        const string second = "echo second";

        var model = new ScenarioModel(Command(check), Command(second), new("done"));

        await using var runtime = await new RuntimeFactory(options).ComposeAsync("inputs", model, default, observer);

        var result = await runtime.Runner.RunAsync(new("inputs", "Verify")
        {
            Requirements = [new(check), new(second)]
        });

        Assert.Equal(expected, result.Outcome);

        Assert.All(result.Evidence, item => Assert.True(item.Before?.Matches(item.After)));

        Assert.NotNull(result.FinalWorkspace);

        Directory.Move(options.Workspace, Path.Combine(_root.FullName, "moved"));

        var inspection = await new SessionArchive(options.Home).InspectAsync("inputs");

        Assert.Equal(expected, inspection.Outcome);
    }

    private static void ChangeInput(string change, string file)
    {
        if (change == "edit")
        {
            File.WriteAllText(file, "b");
        }
        else if (change == "create")
        {
            File.WriteAllText(file + ".new", "b");
        }
        else if (change == "remove")
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task UnreadableInputPreventsVerification()
    {
        var options = Options;

        await using var guard = File.Open(Path.Combine(options.Workspace, "locked"), FileMode.CreateNew, FileAccess.Write, FileShare.None);

        const string check = "echo check";

        var model = new ScenarioModel(Command(check), new("done"));

        await using var runtime = await new RuntimeFactory(options).ComposeAsync("locked", model, default);

        var result = await runtime.Runner.RunAsync(new("locked", "Verify")
        {
            Requirements = [new(check)]
        });

        Assert.Equal(TaskOutcome.Partial, result.Outcome);

        Assert.Null(Assert.Single(result.Evidence).Before);

        Assert.Null(result.FinalWorkspace);
    }

    [Fact]
    public async Task GeneratedDirectoriesExcludedButPathAndContentCount()
    {
        string project = Options.Workspace;

        string file = Path.Combine(project, "dirty");

        File.WriteAllText(file, "abc");

        var guard = new ProjectWorkspace(project);

        var first = await guard.ObserveAsync(default);

        string generated = Directory.CreateDirectory(Path.Combine(project, "obj")).FullName;

        File.WriteAllText(Path.Combine(generated, "output"), "ignore");

        Assert.True(first?.Matches(await guard.ObserveAsync(default)));

        File.Move(file, file + ".new");

        Assert.False(first?.Matches(await guard.ObserveAsync(default)));
    }

    [Fact]
    public void MissingWorkspaceProofCannotVerify()
    {
        var request = new Request("run", "check") { Requirements = [new("test")] };

        var command = new Evidence(1, "host", ToolEffect.Command, "test", ToolResultCode.Success, 0, null, DateTimeOffset.UtcNow)
        {
            Capability = nameof(ToolPurpose.Execute)
        };

        var state = new State(request, "", "", [], [], new()) { Evidence = [command] };

        Assert.Equal(TaskOutcome.Partial, CompletionEvaluator.Evaluate(state, Reason.Completed));
    }
}
