using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using AgentHarness.Tests.Models;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class TaskPlanIntegrationTests
{
    [Fact]
    public async Task PrematureReplyGivesActionableReminderBeforeBlocking()
    {
        var state = await Run([new(Call: Create), new("Summary"), new("Summary")]);

        Assert.Equal(Reason.PlanBlocked, state.Stop);

        Assert.Contains("complete_step", state.Unresolved);

        Assert.Contains("ready to present", state.Unresolved);
    }

    [Fact]
    public async Task PrematureReplyCanRecoverByClosingTheReportingStep()
    {
        var state = await Run([new(Call: Create), new("Summary"), new(Call: Done), new("Checked")]);

        Assert.Equal(Reason.Completed, state.Stop);

        Assert.Equal("Checked", state.Answer);

        Assert.True(state.Plan!.Reviewing);
    }

    [Fact]
    public void InspectionBeforePlanningPromptsCreation()
    {
        var state = new State(new("plan", "Run a script"), "read", "model",
            [new("assistant", "list"), new("user", "list_directory ok: files")], [], new())
        {
            Plan = TaskPlans.Create()
        };

        var messages = new ContextManager().Build(state, [], 4096).Input.Messages;

        Assert.Contains("create_plan", messages[^1].Text);

        Assert.DoesNotContain("complete_step", messages[^1].Text);
    }

    [Fact]
    public void CompactionKeepsCorrectionsAndOrderedCommandResults()
    {
        var request = new Request("plan", "Repair it")
        {
            Conversation = [new("user", "Keep the other files"), new("assistant", "Yes"),
                    new("user", "Use the new target"), new("assistant", new string('x', 8000))]
        };

        var state = new State(request, "read", "model",
            [new("assistant", "run"), new("user", "run_command ok: exit 0 " + new string('a', 500) + " child failed" +
                new string('z', 85) + "\nOutput id: 0123456789abcdef0123456789abcdef Use get_output with offset and limit to read more. Negative offsets read from the end."),
             new("assistant", "read"), new("user", "read_file ok: " + new string('x', 9000))], [], new())
        {
            Plan = new TaskPlan(["Repair"], 1)
        };

        var frame = new ContextManager().Build(state, [], 2048);

        Assert.True(frame.Compacted);

        Assert.Contains(frame.Input.Messages, m => m.Text.Contains("Use the new target"));

        Assert.Contains(frame.Input.Messages, m => m.Text.Contains("child failed"));

        Assert.Contains(frame.Input.Messages, m => m.Text.Contains("Keep the other files"));

        Assert.Contains(frame.Input.Messages, m => m.Text.Contains("0123456789abcdef0123456789abcdef"));

        Assert.DoesNotContain(frame.Input.Messages, m => m.Text.Contains("Use get_output"));
    }

    [Fact]
    public async Task MissingRerunCanBeAddedDuringReview()
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            var policy = new Policy(root, new(Profile.Project), (_, _) => ValueTask.FromResult(true));

            var tools = new Toolbox(root, new Skills([]), policy, runHost: (_, _) => ValueTask.FromResult(new Output("PASS", ExitCode: 0)));

            Call create = new("create_plan", """{"steps":["Fix"]}""");

            Call write = new("write_file", """{"path":"a.txt","content":"ok"}""");

            Call done = new("complete_step");

            Call amend = new("amend_plan", """{"steps":["Rerun"]}""");

            Call test = new("run_command", """{"command":"custom-check"}""");

            var model = RecordedResponses.From([new(Call: create), new(Call: write), new(Call: done), new(Call: amend),
                new(Call: test), new(Call: done), new("Passed")]);

            var runner = new AgentRunner(model, tools, tools, policy, new RunnerStore(), new ContextManager());

            var state = await runner.RunAsync(new("plan", "Fix then rerun")
            {
                RequirePlan = true
            });

            Assert.Equal(Reason.Completed, state.Stop);

            Assert.True(File.Exists(Path.Combine(root, "a.txt")));

            Assert.Contains(state.History, m => m.Text.StartsWith("run_command ok:"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void CompletedPlanAsksForResultsInsteadOfAnotherUpdate()
    {
        var plan = new TaskPlan(["Build"], 1);

        var state = new State(new("plan", "Build"), "read", "model", [new("assistant", "tool"), new("user", "ok")], [], new()) { Plan = plan };

        var messages = new ContextManager().Build(state, [], 4096).Input.Messages;

        var prompt = messages[0].Text;

        Assert.DoesNotContain("Build", messages[^1].Text);

        Assert.Contains("Review the original request", prompt);

        Assert.DoesNotContain("Use update_plan before", prompt);
    }

    [Fact]
    public async Task ReviewCannotExecuteWithoutAmendment()
    {
        var state = await Run([new(Call: Create), new(Call: Done), new(Call: Command), new("BLOCKED: Missing verification")]);

        Assert.Equal(Reason.PlanBlocked, state.Stop);

        Assert.Contains("Missing verification", state.Plan!.Blocker);

        Assert.DoesNotContain(state.History, x => x.Text.StartsWith("run_command ok:"));
    }

    [Fact]
    public async Task EarlyMutationIsBlockedAndConsecutiveCompletionsAdvance()
    {
        Call start = new("create_plan", """{"steps":["A","B","C"]}""");

        var state = await Run([new(Call: Command), new(Call: start), new(Call: Done), new(Call: Done), new(Call: Done), new("Done")]);

        Assert.Equal(Reason.Completed, state.Stop);

        Assert.Equal(3, state.Plan!.Cursor);

        Assert.StartsWith("run_command failed:", state.History[1].Text);
    }

    [Fact]
    public async Task SecondReviewCannotRecoverAgain()
    {
        Call recover = new("amend_plan", """{"steps":["Check"]}""");

        var state = await Run([new(Call: Create), new(Call: Done), new(Call: recover), new(Call: Done), new(Call: recover)]);

        Assert.Equal(Reason.PlanBlocked, state.Stop);

        Assert.True(state.Plan!.Recovered);

        Assert.Contains("after recovery", state.Answer);
    }

    [Fact]
    public async Task CommandDenialIsTerminal()
    {
        var state = await Run([new(Call: Create), new(Call: Command), new(Call: Command)]);

        Assert.Equal(Reason.PlanBlocked, state.Stop);

        Assert.Equal(1, state.Metrics.Denials);

        Assert.Contains("denied", state.Plan!.Blocker);
    }

    private static readonly Call Create = new("create_plan", """{"steps":["Inspect"]}""");

    private static readonly Call Done = new("complete_step");

    private static readonly Call Command = new("run_command", """{"command":"echo ok"}""");

    private static async Task<State> Run(Delta[] replies)
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            var policy = new Policy(root, new(Profile.Project), (_, _) => ValueTask.FromResult(false));

            var tools = new Toolbox(root, new Skills([]), policy);

            var runner = new AgentRunner(RecordedResponses.From(replies), tools, tools, policy, new RunnerStore(), new ContextManager());

            var result = await runner.RunAsync(new("plan", "Inspect")
            {
                RequirePlan = true
            });

            return result;
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InstructionsAndPlanSurviveCompaction()
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            Directory.CreateDirectory(Path.Combine(root, "sub"));

            File.WriteAllText(Path.Combine(root, "AGENTS.md"), "Root instructions");

            File.WriteAllText(Path.Combine(root, "sub", "AGENTS.md"), "Nested instructions");

            var context = new WorkspaceContext(root, new ContextManager());

            var files = context.InstructionFiles(new(BuiltinToolNames.ReadFile, """{"path":"sub/a.txt"}"""));

            var state = new State(new("plan", "Inspect"), "read", "model",
                [new("assistant", "action"), new("user", new string('x', 5000))], [], new())
            {
                InstructionFiles = files,
                Plan = TaskPlans.Create()
            };

            var frame = context.Build(state, [], 2048);

            Assert.True(frame.Compacted);

            Assert.Contains(frame.Input.Messages, m => m.Text.Contains("Root instructions", StringComparison.Ordinal));

            Assert.Contains(frame.Input.Messages, m => m.Text.Contains("Nested instructions", StringComparison.Ordinal));

            Assert.Contains("Task plan:", frame.Input.Messages[0].Text);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void OversizedInstructionsStopAtTheContextLimit()
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            File.WriteAllText(Path.Combine(root, "AGENTS.md"), new string('x', 16001));

            var context = new WorkspaceContext(root, new ContextManager());

            var state = new State(new("plan", "Inspect"), "read", "model", [], [], new());

            Assert.Equal(2048, context.Build(state, [], 2048).Tokens);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task InterruptedReviewResumesWithoutReplayingEdits()
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            var policy = new Policy(root, new(Profile.Project), (_, _) => ValueTask.FromResult(true));

            var tools = new Toolbox(root, new Skills([]), policy);

            var store = new RunnerStore();

            Call write = new("write_file", """{"path":"file.txt","content":"once"}""");

            Call recover = new("amend_plan", """{"steps":["Check"]}""");

            var model = RecordedResponses.From([new(Call: Create), new(Call: write), new(Call: Done), new(Call: recover)]);

            var runner = new AgentRunner(model, tools, tools, policy, store, new ContextManager());

            var state = await runner.RunAsync(new("resume", "Create and check", new(Turns: 4))
            {
                RequirePlan = true
            });

            Assert.Equal(Reason.TurnLimit, state.Stop);

            store.State = Restore(state);

            var next = new AgentRunner(RecordedResponses.From([new(Call: Done), new(Call: recover)]),
                tools, tools, policy, store, new ContextManager());

            var resumed = await next.ResumeAsync("resume");

            Assert.Equal(Reason.PlanBlocked, resumed.Stop);

            Assert.Equal(1, resumed.History.Count(m => m.Text.StartsWith("write_file ok:")));

            Assert.Equal("once", await File.ReadAllTextAsync(Path.Combine(root, "file.txt")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static State Restore(State state)
    {
        var loaded = System.Text.Json.JsonSerializer.Deserialize<State>(Wire.Encode(state), Wire.Json)!;

        var restored = loaded with
        {
            Metrics = loaded.Metrics with
            {
                Turns = 0
            }
        };

        return restored;
    }

    [Fact]
    public async Task ResumeKeepsTheSavedPlan()
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            var policy = new Policy(root, new(Profile.Project), (_, _) => ValueTask.FromResult(true));

            var tools = new Toolbox(root, new Skills([]), policy);

            var store = new RunnerStore();

            var first = new AgentRunner(RecordedResponses.From([new(Call: Create), new("Still working")]),
                tools, tools, policy, store, new ContextManager());

            var state = await first.RunAsync(new("resume-plan", "Review", new(Turns: 2))
            {
                RequirePlan = true
            });

            Assert.Equal(Reason.TurnLimit, state.Stop);

            store.State = Restore(state);

            var next = new AgentRunner(RecordedResponses.From([new(Call: Done), new("Done")]),
                tools, tools, policy, store, new ContextManager());

            var resumed = await next.ResumeAsync("resume-plan");

            Assert.Equal(Reason.Completed, resumed.Stop);

            Assert.True(resumed.Plan!.Reviewing);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
