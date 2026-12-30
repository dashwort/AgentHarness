using AgentHarness.Composition;
using AgentHarness.Domain;
using AgentHarness.Protocol;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class ContinuationTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    private readonly List<Call> _approved = [];

    private RuntimeOptions Settings => new(_root.CreateSubdirectory("work").FullName,
        _root.CreateSubdirectory("state").FullName, new(Profile.Project), new(Turns: 40, Actions: 40, Tokens: 300000), [])
    {
        Confirm = (call, _) =>
        {
            _approved.Add(call);

            var granted = ValueTask.FromResult(true);

            return granted;
        }
    };

    private static readonly Delta Check = new(Call: new("run_command", """{"command":"echo ok"}"""));

    private static Request Job => new("job", "Check the work") { Requirements = [new("echo ok")] };

    [Fact]
    public async Task IncompleteAnswerPreservesPrivateFilesUntilVerified()
    {
        var options = Settings with
        {
            EnabledTools = ["task_write", "write_file", "run_command"]
        };

        var note = new Delta(Call: new("task_write", """{"path":"note","content":"draft"}"""));

        var factory = new RuntimeFactory(options);

        await using (var first = await factory.ComposeAsync("job", new ScenarioModel(note, new("done")), default))
        {
            var partial = await first.Runner.RunAsync(Job);

            Assert.Equal(TaskOutcome.Partial, partial.Outcome);

            await Assert.ThrowsAsync<InvalidOperationException>(() => first.Runner.RunAsync(Job));
        }

        var file = Path.Combine(options.Home, "runs", "job", "extensions", "note");

        Assert.Equal("draft", File.ReadAllText(file));

        await using var second = await factory.ComposeAsync("job", new ScenarioModel(Check, new("done")), default);

        var final = await second.Runner.ResumeAsync("job");

        Assert.Equal(TaskOutcome.Verified, final.Outcome);

        Assert.Single(_approved);

        Assert.False(File.Exists(file));

        Assert.Equal(final.Revision, (await second.Runner.ResumeAsync("job")).Revision);
    }

    [Fact]
    public async Task DirectAnswerCannotDisablePlanningOnResume()
    {
        var factory = new RuntimeFactory(Settings);

        await using (var first = await factory.ComposeAsync("job", new ScenarioModel(new Delta("done")), default))
        {
            var result = await first.Runner.RunAsync(Job with
            {
                Planning = PlanningMode.BeforeWork
            });

            Assert.Equal(TaskOutcome.Partial, result.Outcome);
        }

        var model = new ScenarioModel(new Delta(Call: new("block_plan", """{"reason":"stop"}""")));

        await using var second = await factory.ComposeAsync("job", model, default);

        await second.Runner.ResumeAsync("job");

        Assert.Contains(model.Inputs[0].Tools, tool => tool.Name == "create_plan");

        Assert.DoesNotContain(model.Inputs[0].Tools, tool => tool.Name == "write_file");
    }

    [Fact]
    public async Task ResumeContinuesWithNextOperationWithoutRepeatingTheFirst()
    {
        var factory = new RuntimeFactory(Settings);

        var plan = new Delta(Call: new("create_plan", """{"steps":["write_file a","write_file b"]}"""));

        var model = new ScenarioModel(plan, new(Call: new("write_file", """{"path":"a","content":"one"}""")));

        State partial;

        await using (var first = await factory.ComposeAsync("job", model, default))
        {
            partial = await first.Runner.RunAsync(new("job", "Create two files", new(Turns: 2))
            {
                Planning = PlanningMode.BeforeWork
            });

            Assert.Equal(Reason.TurnLimit, partial.Stop);

            Assert.Equal(1, partial.Plan!.Cursor);

            Assert.DoesNotContain(model.Inputs[1].Tools, tool => tool.Name == "complete_step");
        }

        var next = new ScenarioModel(new(Call: new("write_file", """{"path":"b","content":"two"}""")), new("done"));

        await using var second = await factory.ComposeAsync("job", next, default);

        var decision = new RecoveryDecision(RecoveryAction.Extend, Turns: 2).For(partial, "continue");

        var final = await second.Runner.RecoverAsync("job", decision);

        Assert.Equal(2, final.Plan!.Cursor);

        Assert.Equal(["a", "b"], final.Evidence.Where(item => item.Effect == ToolEffect.Write).Select(item => item.Resource));
    }

    [Fact]
    public async Task FullRecoveredPlanCanVerifyWithoutReplayingWork()
    {
        var steps = Enumerable.Range(1, 19).Select(number => "step " + number).ToArray();

        var create = new Delta(Call: new("create_plan", Wire.Encode(new
        {
            steps
        })));

        var complete = new Delta(Call: new("complete_step"));

        var amend = new Delta(Call: new("amend_plan", """{"steps":["last"]}"""));

        var model = new ScenarioModel([create, .. Enumerable.Repeat(complete, 19), amend, complete, new("done")]);

        var factory = new RuntimeFactory(Settings);

        await using (var first = await factory.ComposeAsync("job", model, default))
        {
            var partial = await first.Runner.RunAsync(Job with
            {
                Planning = PlanningMode.Required
            });

            Assert.Equal(TaskOutcome.Partial, partial.Outcome);

            Assert.True(partial.Plan?.Recovered);

            Assert.Equal(20, partial.Plan?.Cursor);
        }

        var next = new ScenarioModel(Check, new("done"));

        await using var second = await factory.ComposeAsync("job", next, default);

        var final = await second.Runner.ResumeAsync("job");

        Assert.Equal(TaskOutcome.Verified, final.Outcome);

        Assert.Contains(next.Inputs[0].Tools, tool => tool.Name == "run_command");

        Assert.Single(_approved);

        Assert.Contains("remaining required commands", next.Inputs[0].Messages[0].Text);

        Assert.Equal(25, final.Metrics.Turns);
    }

    [Fact]
    public async Task RepeatedFailedChecksCanBeRetriedExplicitly()
    {
        var model = new ScenarioModel(Check, Check, new("done"), Check, new("done"));

        var tools = new RunnerCounter
        {
            Tools = [new("run_command", "check", Initial: true, Effect: ToolEffect.Command)
            {
                Registration = new("command", Purpose: ToolPurpose.Execute)
            }]
        };

        var protocol = new JsonModelProtocol();

        var runner = new Application.AgentRunner(model, tools, new RunnerStore(), protocol, new Application.ContextManager(protocol));

        var first = await runner.RunAsync(Job);

        Assert.Equal(TaskOutcome.Failed, first.Outcome);

        var resumed = await runner.ResumeAsync("job");

        Assert.Equal(3, tools.Count);

        Assert.Equal(5, resumed.Metrics.Turns);

        Assert.Equal(2, resumed.EvidenceStart);
    }

    [Fact]
    public async Task UnresolvedDenialRequiresExplicitOperatorDecision()
    {
        var model = new ScenarioModel(new(Call: new("write_file", """{"path":"skills/file","content":"x"}""")), new("done"));

        var settings = Settings;

        var restricted = settings with
        {
            SkillRoots = [Directory.CreateDirectory(Path.Combine(settings.Workspace, "skills")).FullName]
        };

        await using var runtime = await new RuntimeFactory(restricted).ComposeAsync("restricted", model, default);

        var result = await runtime.Runner.RunAsync(new("restricted", "Write"));

        Assert.Equal(TaskOutcome.Blocked, result.Outcome);

        Assert.False(result.CanResume);

        Assert.Contains(RecoveryAction.Unblock, result.AllowedRecovery);

        var stopped = await runtime.Runner.ResumeAsync("restricted");

        Assert.Equal(result.Revision, stopped.Revision);

        Assert.Equal(2, model.Inputs.Count);
    }

    public void Dispose()
    {
        _root.Delete(true);
    }
}
