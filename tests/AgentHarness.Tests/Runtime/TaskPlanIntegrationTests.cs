using AgentHarness.Protocol;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Tests.Models;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class TaskPlanIntegrationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OptionalPlanningRunsDirectlyOrTracksRemainingWork(bool track)
    {
        var tools = new RunnerCounter { Tools = [new("save", "save", Initial: true, Effect: ToolEffect.Write)] };

        var plan = new Delta(Call: new("create_plan", """{"steps":["save"]}"""));

        var save = new Delta(Call: new("save"));

        var model = new ScenarioModel(save, new("done"));

        if (track)
        {
            model = new ScenarioModel(plan, save, new("done"));
        }

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

        var state = await runner.RunAsync(new("optional", "Save")
        {
            Planning = PlanningMode.Optional,
            Conversation = [new("user", "Access?"), new("assistant", "No access")]
        });

        Assert.Equal(Reason.Completed, state.Stop);

        Assert.Equal(1, tools.Count);

        Assert.Equal(TaskOutcome.Unverified, state.Outcome);

        Assert.Equal(track, state.Plan?.Reviewing == true);

        Assert.Contains("Available now: save", model.Inputs[0].Messages.Last().Text);

        Assert.Equal(["save", "create_plan"], model.Inputs[0].Tools.Select(tool => tool.Name));
    }

    [Theory]
    [InlineData("inspect_data", ToolEffect.Inspect, 1)]
    [InlineData("read_file", ToolEffect.Write, 0)]
    [InlineData("list_directory", ToolEffect.Unknown, 0)]
    public async Task InspectionBeforePlanningUsesDeclaredEffect(string name, ToolEffect effect, int expected)
    {
        var tools = new RunnerCounter { Tools = [new(name, "custom", Initial: true, Effect: effect)] };

        var model = RecordedResponses.From([new(Call: new(name)), new(Call: Create), new(Call: Done), new("done")]);

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

        await runner.RunAsync(new("plan", "Inspect")
        {
            Planning = PlanningMode.Required
        });

        Assert.Equal(expected, tools.Count);
    }

    [Fact]
    public async Task OptionalPlanAllowsAReadAndAnExactAnswer()
    {
        var tools = new RunnerCounter { Tools = [new("inspect", "read", Initial: true, Effect: ToolEffect.Inspect)] };

        var model = new ScenarioModel(new(Call: new Call("inspect") { ProviderCallId = "prior" }), new("1"));

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

        var state = await runner.RunAsync(new("read", "Return the value only")
        {
            Planning = PlanningMode.BeforeWork,
            Conversation = [new("user", "Do not use tools"), new("assistant", "OK")]
        });

        Assert.Equal(Reason.Completed, state.Stop);

        Assert.Equal(TaskOutcome.Answered, state.Outcome);

        Assert.Null(state.Plan);

        Assert.Equal(2, model.Inputs.Count);

        var messages = model.Inputs[1].Messages;

        Assert.Equal("prior", messages[^3].Invocation?.ProviderCallId);

        Assert.Contains("inspect ok:", messages[^2].Text);

        Assert.Contains("Return the value only", messages[^1].Text);

        Assert.DoesNotContain("enable the permitted tools", messages[^1].Text);
    }

    [Fact]
    public async Task FailedInspectionStillRequiresAPlanAfterAnotherRead()
    {
        var model = new ScenarioModel(new(Call: new("read_file", """{"path":"missing"}""")),
            new(Call: new("list_directory")), new("done"), new("done"));

        var root = Directory.CreateTempSubdirectory();

        try
        {
            var tools = new Toolbox(root.FullName, new Skills([]), new Policy(root.FullName, new(Profile.Project)));

            var protocol = new JsonModelProtocol();

            var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

            var result = await runner.RunAsync(new("read", "Inspect")
            {
                Planning = PlanningMode.BeforeWork
            });

            Assert.Equal(Reason.PlanBlocked, result.Stop);

            Assert.Equal(ToolResultCode.Success, result.Evidence[1].Result);

            Assert.DoesNotContain("read-only questions directly", model.Inputs[2].Messages[0].Text);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task ChatAnswersInOneTurnWithoutAPlan()
    {
        var state = await Run([new("Hello")], PlanningMode.BeforeWork);

        Assert.Equal(TaskOutcome.Answered, state.Outcome);

        Assert.Null(state.Plan);

        Assert.Equal(1, state.Metrics.ModelCalls);
    }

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
    public void ToolResultTextCannotMasqueradeAsPlanMetadata()
    {
        var state = new State(new("plan", "Inspect"), "read", "model",
            [new("assistant", "read request"), new("user", "create_plan ok: example from a file")], [], new())
        {
            Plan = new TaskPlan(["Read"])
        };

        var messages = new ContextManager(new JsonModelProtocol()).Build(state, [], 4096).Input.Messages;

        Assert.Contains(messages, message => message.Text.Contains("example from a file"));
    }

    [Fact]
    public void InspectionBeforePlanningPromptsCreation()
    {
        var state = new State(new("plan", "Run a script"), "read", "model",
            [new("assistant", "list"), new("user", "list_directory ok: files")], [], new())
        {
            Plan = TaskPlans.Create()
        };

        var messages = new ContextManager(new JsonModelProtocol()).Build(state, [], 4096).Input.Messages;

        Assert.Contains("create_plan", messages[^1].Text);

        Assert.DoesNotContain("complete_step", messages[^1].Text);
    }

    [Theory]
    [InlineData(PlanningMode.Required)]
    [InlineData(PlanningMode.Optional)]
    public void CompactionKeepsCorrectionsAndOrderedCommandResults(PlanningMode mode)
    {
        var request = new Request("plan", "Repair it")
        {
            Planning = mode,
            Conversation = [new("user", "Keep the other files"), new("assistant", "Yes"),
                    new("user", "Use the new target"), new("assistant", new string('x', 8000))]
        };

        var state = new State(request, "read", "model",
            [new("assistant", "run"), new("user", "run_command ok: exit 0 " + new string('a', 500) + " child failed" +
                new string('z', 85) + "\nOutput id: 0123456789abcdef0123456789abcdef Use get_output with offset and limit to read more. Negative offsets read from the end.")
            {
                Receipt = new("run_command", ToolResultCode.Success, "0123456789abcdef0123456789abcdef")
            },
             new("assistant", "read"), new("user", "read_file ok: " + new string('x', 9000))
             {
                 Receipt = new("read_file", ToolResultCode.Success)
             }], [], new());

        if (mode == PlanningMode.Required)
        {
            state = state with
            {
                Plan = new TaskPlan(["Repair"], 1)
            };
        }

        var frame = new ContextManager(new JsonModelProtocol()).Build(state, [], 2048);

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

            var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

            var state = await runner.RunAsync(new("plan", "Fix then rerun")
            {
                Planning = PlanningMode.Required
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

        var messages = new ContextManager(new JsonModelProtocol()).Build(state, [], 4096).Input.Messages;

        var prompt = messages[0].Text;

        Assert.DoesNotContain("Build", messages[^1].Text);

        Assert.Contains("Review the original request", prompt);

        Assert.DoesNotContain("Use update_plan before", prompt);
    }

    [Fact]
    public void ReviewExplainsHowToInspectWithoutInventingExtraRequirements()
    {
        var request = new Request("review", "Save a file")
        {
            Planning = PlanningMode.BeforeWork
        };

        var state = new State(request, "project", "model", [], [], new())
        {
            Plan = new TaskPlan(["write_file a"], 1)
        };

        var input = new ContextManager(new JsonModelProtocol()).Build(state, [], 4096).Input;

        Assert.Contains("successful tool results", input.Messages[0].Text);

        Assert.Contains("amend_plan", input.Messages[0].Text);

        Assert.Contains("inspection", input.Messages[0].Text);

        Assert.DoesNotContain("report only verified results", input.Messages[0].Text);
    }

    [Fact]
    public async Task AnswerTextCannotChangePlanStatus()
    {
        var result = await Run([new(Call: Create), new(Call: Done), new("BLOCKED: is a sample label.")]);

        Assert.Equal(Reason.Completed, result.Stop);

        Assert.Null(result.Plan!.Blocker);
    }

    [Fact]
    public async Task ReviewCannotExecuteWithoutAmendment()
    {
        var state = await Run([new(Call: Create), new(Call: Done), new(Call: Command), new(Call: new("block_plan", """{"reason":"Missing verification"}"""))]);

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

    [Fact]
    public async Task AmendmentCannotReplaceWorkWithInspectionOnly()
    {
        var amend = new Call("amend_plan", """{"steps":["list_directory ."]}""");

        var state = await Run([new(Call: TwoFiles), new(Call: amend), new(Call: new("list_directory", """{"path":"."}""")),
            new("done"), new("done")], PlanningMode.BeforeWork);

        Assert.Equal(ToolResultCode.Failure, state.Evidence[1].Result);

        Assert.Equal(Reason.PlanBlocked, state.Stop);
    }

    [Fact]
    public async Task CanRecheckAfterEditingAndPlanSeveralEdits()
    {
        var start = new Call("create_plan", """{"steps":["run_command test","edit_file a","read_file a","edit_file a","run_command test"]}""");

        var state = await Run([new(Call: start), new(Call: new("block_plan", """{"reason":"waiting"}"""))],
            PlanningMode.BeforeWork);

        Assert.Equal(ToolResultCode.Success, state.Evidence[0].Result);

        Assert.NotNull(state.Evidence[0].ActionKey);
    }

    [Theory]
    [InlineData("list_directory", "{}")]
    [InlineData("search_content", "{\"query\":\"example\"}")]
    public async Task OmittedProjectRootMatchesPlannedRoot(string tool, string arguments)
    {
        var plan = new Call("create_plan", Wire.Encode(new
        {
            steps = new[] { tool + " ." }
        }));

        var state = await Run([new(Call: plan), new(Call: new(tool, arguments)), new("done")], PlanningMode.BeforeWork);

        Assert.Equal(ToolResultCode.Success, state.Evidence[1].Result);

        Assert.Equal(1, state.Plan!.Cursor);

        Assert.Equal(Reason.Completed, state.Stop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReviewAllowsReadBackWithoutReopeningWrites(bool amended)
    {
        var start = new Call("create_plan", """{"steps":["write_file a"]}""");

        var amend = new Call("amend_plan", """{"steps":["write_file b"]}""");

        var read = new Call("read_file", """{"path":"a"}""");

        Delta[] replies = [new(Call: start), new(Call: FirstFile)];

        if (amended)
        {
            replies = [.. replies, new(Call: amend), new(Call: SecondFile)];
        }

        var state = await Run([.. replies, new(Call: read), new("done")], PlanningMode.BeforeWork);

        Assert.Equal(Reason.Completed, state.Stop);

        Assert.Equal(ToolResultCode.Success, state.Evidence[^1].Result);

        Assert.Contains("first", state.Evidence[^1].ResultText);

        Assert.True(state.Plan!.Reviewing);

        Assert.Equal(amended, state.Plan.Recovered);
    }

    [Fact]
    public async Task ReviewStillRejectsUnplannedEffects()
    {
        var state = await Run([new(Call: TwoFiles), new(Call: FirstFile), new(Call: SecondFile),
            new(Call: Command), new(Call: FirstFile), new("done")], PlanningMode.BeforeWork);

        Assert.Equal(2, state.Plan!.Cursor);

        Assert.Equal(0, state.Metrics.Denials);

        Assert.Equal(ToolResultCode.Failure, state.Evidence[3].Result);

        Assert.Equal(ToolResultCode.Failure, state.Evidence[4].Result);
    }

    private static readonly Call TwoFiles = new("create_plan", """{"steps":["write_file a","write_file b"]}""");

    private static readonly Call FirstFile = new("write_file", """{"path":"a","content":"first"}""");

    private static readonly Call SecondFile = new("write_file", """{"path":"b","content":"second"}""");

    [Fact]
    public async Task LongPathsNeverProduceATruncatedAmendment()
    {
        var path = new string('a', 238);

        var write = new Call("write_file", $$"""{"path":"{{path}}","content":"test"}""");

        var state = await Run([new(Call: TwoFiles), new(Call: write), new("done"), new("done")], PlanningMode.Optional);

        Assert.Equal(ToolResultCode.Failure, state.Evidence[1].Result);

        Assert.DoesNotContain("call amend_plan with", state.Evidence[1].ResultText);
    }

    [Fact]
    public async Task DescriptiveFileStepShowsExactAmendmentWithoutExecutingTheMismatch()
    {
        var plan = new Call("create_plan", """{"steps":["write_file a with the original contents","write_file b"]}""");

        var fix = new Call("amend_plan", TwoFiles.Arguments);

        var state = await Run([new(Call: plan), new(Call: FirstFile), new(Call: fix),
            new(Call: FirstFile), new(Call: SecondFile), new("done")], PlanningMode.Optional);

        Assert.Equal(ToolResultCode.Failure, state.Evidence[1].Result);

        Assert.Contains("write_file a with the original contents", state.Evidence[1].ResultText);

        Assert.Contains("\"write_file a\"", state.Evidence[1].ResultText);

        Assert.Equal(ToolResultCode.Success, state.Evidence[3].Result);

        Assert.Equal(2, state.Plan!.Cursor);
    }

    [Fact]
    public async Task ProgressRequiresMatchingSuccessfulWork()
    {
        var state = await Run([new(Call: TwoFiles), new(Call: Done), new(Call: SecondFile), new(Call: new("list_directory")),
            new("finished"), new("finished")], PlanningMode.BeforeWork);

        Assert.Equal(0, state.Plan!.Cursor);

        Assert.Equal(Reason.PlanBlocked, state.Stop);

        Assert.DoesNotContain(state.Evidence, item => item.Effect == ToolEffect.Write && item.Result == ToolResultCode.Success);
    }

    [Fact]
    public async Task OrderedWritesAdvanceWithoutManualCompletionOrReplay()
    {
        var state = await Run([new(Call: TwoFiles), new(Call: FirstFile), new(Call: SecondFile), new("finished")],
            PlanningMode.BeforeWork);

        Assert.Equal(Reason.Completed, state.Stop);

        Assert.Equal(2, state.Plan!.Cursor);

        Assert.Equal(TaskOutcome.Unverified, state.Outcome);

        Assert.Equal(["a", "b"], state.Evidence.Where(item => item.Effect == ToolEffect.Write).Select(item => item.Resource));

        Assert.All(state.Evidence, item => Assert.Equal(ToolResultCode.Success, item.Result));
    }

    [Fact]
    public async Task FailedWriteCannotBeMarkedComplete()
    {
        var edit = new Call("edit_file", """{"path":"a","old":"missing","new":"after"}""");

        var start = new Call("create_plan", """{"steps":["edit_file a"]}""");

        var state = await Run([new(Call: start), new(Call: edit), new(Call: Done), new("done"), new("done")],
            PlanningMode.BeforeWork);

        Assert.Equal(0, state.Plan!.Cursor);

        Assert.NotEqual(Reason.Completed, state.Stop);
    }

    [Fact]
    public async Task AmendCannotRepeatCompletedWork()
    {
        var repeat = new Call("amend_plan", """{"steps":[" write_file a "]}""");

        var state = await Run([new(Call: TwoFiles), new(Call: FirstFile), new(Call: repeat), new(Call: SecondFile),
            new("finished")], PlanningMode.BeforeWork);

        Assert.Equal(ToolResultCode.Failure, state.Evidence[2].Result);

        Assert.Equal(["write_file a", "write_file b"], state.Plan!.Items);

        Assert.Equal(2, state.Plan.Cursor);
    }

    private static readonly Call Create = new("create_plan", """{"steps":["Inspect"]}""");

    private static readonly Call Done = new("complete_step");

    private static readonly Call Command = new("run_command", """{"command":"echo ok"}""");

    [Theory]
    [InlineData(PlanningMode.None, Reason.ActionDenied)]
    [InlineData(PlanningMode.Optional, Reason.ActionDenied)]
    [InlineData(PlanningMode.Required, Reason.PlanBlocked)]
    public async Task FirstRefusalCheckpointCannotRepromptAfterRestart(PlanningMode planning, Reason stop)
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var policy = new Policy(root.FullName, new(Profile.Project), (_, _) => ValueTask.FromResult(false));

            var tools = new Toolbox(root.FullName, new Skills([]), policy);

            var store = new RunnerStore();

            Delta[] replies = [new(Call: Command)];

            if (planning == PlanningMode.Required)
            {
                replies = [new(Call: Create), .. replies];
            }

            var model = RecordedResponses.From([.. replies, new("retry")]);

            var protocol = new JsonModelProtocol();

            var runner = new AgentRunner(model, tools, store, protocol, new ContextManager(protocol));

            var denied = await runner.RunAsync(new("denied", "Run")
            {
                Planning = planning
            });

            Assert.Equal(stop, denied.Stop);

            store.State = Assert.IsType<State>(store.FirstDeniedCheckpoint);

            var resumed = await runner.ResumeAsync("denied");

            Assert.Equal(denied.Metrics.ModelCalls, resumed.Metrics.ModelCalls);

            Assert.Equal(stop, resumed.Stop);

            Assert.Equal(TaskOutcome.Blocked, resumed.Outcome);

            Assert.Equal(denied.Answer, resumed.Answer);

            Assert.Equal(denied.Plan?.Blocker, resumed.Plan?.Blocker);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpeningAChecklistDoesNotRepeatADirectEffect(bool intervening)
    {
        var tools = new RunnerCounter
        {
            Tools = [new("save", "save", Initial: true, Effect: ToolEffect.Write), new("other", "other", Initial: true, Effect: ToolEffect.Write)]
        };

        var plan = new Delta(Call: new("create_plan", """{"steps":["save"]}"""));

        var save = new Delta(Call: new("save"));

        var block = new Delta(Call: new("block_plan", """{"reason":"duplicate"}"""));

        var model = new ScenarioModel(save, plan, save, block, new("done"));

        if (intervening)
        {
            model = new ScenarioModel(save, new(Call: new("other")), plan, save, block, new("done"));
        }

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

        var state = await runner.RunAsync(new("repeat", "Save once")
        {
            Planning = PlanningMode.Optional
        });

        Assert.Single(state.Evidence, item => item.Tool == "save" && item.Result == ToolResultCode.Success);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("hidden")]
    [InlineData("")]
    public async Task InvalidOptionalPlanDoesNotStartTracking(string step)
    {
        var tools = new RunnerCounter { Tools = [new("hidden", "deferred"), new("save", "save", Initial: true, Effect: ToolEffect.Write)] };

        var plan = new Call("create_plan", $$"""{"steps":["{{step}}"]}""");

        var model = new ScenarioModel(new(Call: plan), new(Call: new("save")), new("done"));

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

        var state = await runner.RunAsync(new("bad", "Save")
        {
            Planning = PlanningMode.Optional
        });

        Assert.Null(state.Plan);

        Assert.Equal(1, tools.Count);

        Assert.NotEqual(ToolResultCode.Success, state.Evidence[0].Result);

        Assert.Equal(Reason.Completed, state.Stop);
    }

    [Theory]
    [InlineData(Profile.FullAccess, "Commands run without user approval.")]
    [InlineData(Profile.Project, "Each command needs user approval.")]
    [InlineData(Profile.ReadOnly, "Planning is optional")]
    public async Task OptionalGuidanceUsesActualCommandPolicy(Profile access, string expected)
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var policy = new Policy(root.FullName, new(access), (_, _) => ValueTask.FromResult(false));

            var tools = new Toolbox(root.FullName, new Skills([]), policy);

            var model = new ScenarioModel(new Delta("done"));

            var protocol = new JsonModelProtocol();

            var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

            await runner.RunAsync(new("profile", "What can you do?")
            {
                Planning = PlanningMode.Optional,
                Conversation = [new("user", "Access?"), new("assistant", "Commands are unavailable.")]
            });

            var input = Assert.Single(model.Inputs);

            Assert.Contains(expected, input.Messages[0].Text);

            Assert.Contains(expected, input.Messages[^1].Text);

            Assert.Equal(access != Profile.ReadOnly, input.Tools.Any(t => t.Name == "run_command"));

            Assert.Equal(access != Profile.ReadOnly, input.Messages[0].Text.Contains("UTC offset", StringComparison.Ordinal));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task DenialWithoutChecklistCannotReportSuccess()
    {
        var state = await Run([new(Call: Command), new("done")], PlanningMode.None);

        Assert.NotEqual(Reason.Completed, state.Stop);

        Assert.Equal(1, state.Metrics.Denials);
    }

    [Theory]
    [InlineData("read_file", "[]", 0)]
    [InlineData("unknown_call", "{}", 0)]
    [InlineData("run_command", "{}", 0)]
    [InlineData("run_command", "{\"command\":false}", 0)]
    public async Task InvalidCallsHaveTypedReceiptsAndNeverDispatch(string tool, string arguments, int denials)
    {
        var state = await Run([new(Call: new(tool, arguments)), new("stopped")], PlanningMode.None);

        Assert.Null(state.Pending);

        Assert.Equal(denials, state.Metrics.Denials);

        Assert.Equal(ToolResultCode.InvalidArguments, Assert.Single(state.Evidence).Result);

        Assert.Equal(ToolResultCode.InvalidArguments, state.History[^1].Receipt?.Code);
    }

    [Fact]
    public async Task UnsupportedEditAliasDoesNotModifyFiles()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var path = Path.Combine(root.FullName, "note");

            File.WriteAllText(path, "before");

            var policy = new Policy(root.FullName, new(Profile.Project));

            var tools = new Toolbox(root.FullName, new Skills([]), policy);

            var result = await tools.ExecuteAsync(new("apply_patch", """{"path":"note","old":"before","new":"after"}"""), default);

            Assert.True(result.Denied);

            Assert.Equal("before", File.ReadAllText(path));
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static async Task<State> Run(Delta[] replies, PlanningMode planning = PlanningMode.Required)
    {
        string root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            var policy = new Policy(root, new(Profile.Project), (_, _) => ValueTask.FromResult(false));

            var tools = new Toolbox(root, new Skills([]), policy);

            var runner = new AgentRunner(RecordedResponses.From(replies), tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

            var result = await runner.RunAsync(new("plan", "Inspect")
            {
                Planning = planning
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

            var context = new WorkspaceContext(root, new ContextManager(new JsonModelProtocol()));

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

            var context = new WorkspaceContext(root, new ContextManager(new JsonModelProtocol()));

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

            var runner = new AgentRunner(model, tools, store, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

            var state = await runner.RunAsync(new("resume", "Create and check", new(Turns: 4))
            {
                Planning = PlanningMode.Required
            });

            Assert.Equal(Reason.TurnLimit, state.Stop);

            store.State = Restore(state);

            var next = new AgentRunner(RecordedResponses.From([new(Call: Done), new(Call: recover)]),
                tools, store, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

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
                tools, store, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

            var state = await first.RunAsync(new("resume-plan", "Review", new(Turns: 2))
            {
                Planning = PlanningMode.Required
            });

            Assert.Equal(Reason.TurnLimit, state.Stop);

            store.State = Restore(state);

            var next = new AgentRunner(RecordedResponses.From([new(Call: Done), new("Done")]),
                tools, store, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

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
