using AgentHarness.Protocol;
using AgentHarness.Adapters.Models;
using AgentHarness.Adapters.Models.Providers;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Tests.Models;
using System.Text.Json;
using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class ToolAccessTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly List<Call> _requests = [];
    private static readonly string[] Reads = ["list_directory", "search_content", "read_file"];
    private static readonly string[] Blocked = ["write_file", "apply_patch", "git_diff", "launch_app",
        "execute_code", "run_command", "custom", "task_write", "task_run"];

    private ValueTask<bool> Confirm(Call call, CancellationToken token)
    {
        _requests.Add(call);

        var approval = ValueTask.FromResult(true);

        return approval;
    }

    private Toolbox Create(Policy policy, IEnumerable<string>? enabled = null)
    {
        HostTool custom = new(new("custom", "secret handler"), (_, _) => throw new InvalidOperationException());

        var tools = new Toolbox(_root, new Skills([]), policy,
            [custom], enabledTools: enabled);

        return tools;
    }

    [Fact]
    public async Task ReadOnlyOffersReadsAndDiscoveryWithNoHiddenExecutionOrWrites()
    {
        var policy = new Policy(_root, new(Profile.ReadOnly), Confirm);

        var tools = Create(policy);

        var extensions = new SessionExtensions(_root);

        var task = new TaskTools(tools, extensions);

        Assert.Equal([.. Reads, "search_tools"], tools.Tools.Where(t => t.Initial).Select(t => t.Name));

        Assert.Equal([.. Reads, "search_tools"], task.Tools.Where(t => t.Initial).Select(t => t.Name));

        foreach (string name in Blocked)
        {
            Assert.DoesNotContain(task.Tools, t => t.Name == name);

            var search = await task.ExecuteAsync(new("search_tools", Wire.Encode(new
            {
                query = name
            })), default);

            Assert.DoesNotContain(name, search.Text);

            Assert.True((await task.ExecuteAsync(new(name, """{"path":"marker","content":"x","command":"write marker x"}"""), default)).Denied);
        }

        Assert.False(await policy.AllowAsync(new("git_diff"), default));

        Assert.True((await tools.ExecuteAsync(new("run_command", """{"command":"cat marker"}"""), default)).Denied);

        Assert.Empty(_requests);

        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public void ProviderGuidanceUsesOnlyEnabledTools()
    {
        var policy = new Policy(_root, new(Profile.ReadOnly));

        var tools = Create(policy, ["read_file", "write_file", "run_command"]);

        var extensions = new SessionExtensions(_root);

        var registry = new TaskTools(tools, extensions);

        var state = new State(new("test", "Inspect"), policy.Summary, "model", [], [], new());

        var frame = new TaskContext(new ContextManager(new JsonModelProtocol()), extensions).Build(state, [.. registry.Tools.Where(t => t.Initial)], 8192);

        Assert.Equal(["read_file"], frame.Input.Tools.Select(t => t.Name));

        string system = frame.Input.Messages[0].Text;

        foreach (var name in Blocked.Concat(["search_tools", "search_content", "Sandbox", "Filesystem"]))
        {
            Assert.DoesNotContain(name, system, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Single(registry.Tools);
    }

    [Fact]
    public async Task NoFilesystemOrEmptySelectionCannotAddTaskFiles()
    {
        var policy = new Policy(_root, new(Profile.Project, Filesystem: false));

        var tools = Create(policy);

        var registry = new TaskTools(tools, new SessionExtensions(_root));

        Assert.DoesNotContain(registry.Tools, t => Reads.Contains(t.Name) || Blocked.Contains(t.Name));

        var empty = new TaskTools(Create(policy, []), new SessionExtensions(_root));

        Assert.Empty(empty.Tools);

        Assert.True((await empty.ExecuteAsync(new("task_read"), default)).Denied);

        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Theory]
    [InlineData(Profile.ReadOnly, false, false)]
    [InlineData(Profile.Project, true, true)]
    [InlineData(Profile.FullAccess, true, true)]
    public void SelectionsOnlyNarrowCapabilities(Profile mode, bool writes, bool commands)
    {
        var policy = new Policy(_root, new(mode), Confirm);

        var box = Create(policy, ["read_file", "write_file", "run_command", "custom"]);

        var names = box.Tools.Select(t => t.Name).ToArray();

        Assert.Equal(writes, names.Contains("write_file"));

        Assert.Equal(commands, names.Contains("run_command"));

        Assert.DoesNotContain("custom", names);

        Assert.All(box.Tools, t => Assert.True(t.Initial));

        Assert.Empty(Create(policy, []).Tools);
    }

    [Fact]
    public async Task UnclassifiedHostExtensionsStayDisabledEvenWithHostTrust()
    {
        var policy = new Policy(_root, new(Profile.FullAccess));

        var box = Create(policy);

        Assert.True(policy.Trusted);

        Assert.DoesNotContain(box.Tools, t => t.Name == "custom");

        Assert.False(await policy.AllowAsync(new("custom"), default));

        Assert.True((await box.ExecuteAsync(new("custom"), default)).Denied);
    }

    [Theory]
    [InlineData("ollama", Profile.ReadOnly)]
    [InlineData("compatible", Profile.ReadOnly)]
    [InlineData("responses", Profile.ReadOnly)]
    [InlineData("anthropic", Profile.ReadOnly)]
    [InlineData("ollama", Profile.Project)]
    [InlineData("compatible", Profile.Project)]
    [InlineData("responses", Profile.Project)]
    [InlineData("anthropic", Profile.Project)]
    public async Task CoreSchemasMatchAcrossProviders(string provider, Profile mode)
    {
        var policy = new Policy(_root, new(mode), Confirm);

        var registry = new TaskTools(Create(policy), new SessionExtensions(_root));

        var state = new State(new("test", "Inspect"), policy.Summary, "model", [], [], new());

        var context = new TaskContext(new ContextManager(new JsonModelProtocol()), new SessionExtensions(_root), registry);

        var frame = context.Build(state, [.. registry.Tools.Where(t => t.Initial)], 8192);

        string response = provider switch
        {
            "responses" => """data: {"type":"response.completed","response":{}}""",
            "anthropic" => """data: {"type":"message_stop"}""",
            "ollama" => """{"done":true,"message":{"role":"assistant","content":"ok"}}""",
            _ => "data: [DONE]"
        };

        using var handler = new SequenceHandler(response + "\n\n");

        using var client = new HttpClient(handler);

        var url = new Uri("http://localhost");

        IModelProvider model = provider switch
        {
            "responses" => new OpenAiResponsesModel(client, new("model"), url, "test"),
            "anthropic" => new AnthropicModel(client, new("model"), url, "test"),
            _ => new HttpModel(client, new("model"), url, provider == "ollama")
        };

        await foreach (var _ in model.StreamAsync(frame.Input, default))
        {
            Assert.Single(handler.Requests);
        }

        var body = Assert.Single(handler.Requests);

        using var json = JsonDocument.Parse(body);

        var tools = json.RootElement.GetProperty("tools").EnumerateArray().Select(ToolName);

        var expected = ExpectedCore(mode);

        Assert.Equal(expected, tools);

        Assert.Contains("search_tools", body);

    }

    private static string[] ExpectedCore(Profile mode)
    {
        if (mode == Profile.Project)
        {
            string[] project = [.. Reads, "write_file", "edit_file", "run_command", "search_tools"];

            return project;
        }

        string[] readOnly = [.. Reads, "search_tools"];

        return readOnly;
    }

    private static string ToolName(JsonElement definition)
    {
        if (definition.TryGetProperty("function", out var function))
        {
            definition = function;
        }

        var name = definition.GetProperty("name").GetString()!;

        return name;
    }

    [Theory]
    [InlineData(Profile.Project)]
    [InlineData(Profile.FullAccess)]
    [InlineData(Profile.ReadOnly)]
    public void WorkspaceAndTaskAgreeOnCommonTools(Profile mode)
    {
        var policy = new Policy(_root, new(mode), Confirm);

        var workspace = Create(policy);

        var wrapped = new TaskTools(workspace, new SessionExtensions(_root));

        Assert.Equal(workspace.Tools, wrapped.Tools.Where(t => !t.Name.StartsWith("task_", StringComparison.Ordinal)));
    }

    [Fact]
    public void ExplicitOptionalSelectionsRemainReachable()
    {
        var policy = new Policy(_root, new(Profile.ReadOnly));

        var workspace = Create(policy, ["search_tools", "load_skill", "get_output"]);

        Assert.Contains(workspace.Tools, t => t.Initial && t.Name == "search_tools");
    }

    [Fact]
    public void MissingExecutablesAreResolvedForEachNewRun()
    {
        var first = new Policy(_root, new(Profile.Project), Confirm);

        Assert.Contains(Create(first).Tools, t => t.Name == "run_command");

        var second = new Policy(_root, new(Profile.Project), Confirm, executablePath: _root);

        if (OperatingSystem.IsWindows())
        {
            Assert.DoesNotContain(Create(second).Tools, t => t.Name == "run_command");
        }

        Assert.Contains(Create(first).Tools, t => t.Name == "run_command");
    }

    [Fact]
    public async Task EnabledTaskFilesAreReachableWithDiscoveryOff()
    {
        var policy = new Policy(_root, new(Profile.Project));

        var tools = Create(policy, ["read_file", "task_read", "task_run"]);

        var registry = new TaskTools(tools, new SessionExtensions(_root));

        Assert.Equal(["read_file", "task_read"], registry.Tools.Where(t => t.Initial).Select(t => t.Name));

        Assert.DoesNotContain(registry.Tools, t => t.Name == "task_run");

        Assert.True((await registry.ExecuteAsync(new("write_file"), default)).Denied);
    }

    [Fact]
    public void ToolRoutingCannotAcceptADifferentPermissionPolicy()
    {
        var constructor = Assert.Single(typeof(TaskTools).GetConstructors());

        Assert.DoesNotContain(constructor.GetParameters(), parameter => parameter.ParameterType == typeof(Policy));
    }

    [Fact]
    public async Task SettingsFromAnotherPolicyCannotChangeTaskAccess()
    {
        var policy = new Policy(_root, new(Profile.ReadOnly));

        var box = new TaskTools(Create(policy), new SessionExtensions(_root));

        Assert.DoesNotContain(box.Tools, tool => tool.Name == TaskToolNames.Write);

        Assert.True((await box.ExecuteAsync(new("write_file"), default)).Denied);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExtensionCannotRepeatAfterHandlerOrOutputStorageFailure(bool handlerFails)
    {
        int executions = 0;

        var custom = new HostTool(new("custom", "Update an external resource"), (_, _) =>
        {
            executions++;

            if (handlerFails)
            {
                throw new IOException("Lost acknowledgment");
            }

            var large = ValueTask.FromResult(new Output(new string('x', 5000)));

            return large;
        }, AllowInFullAccess: true);

        var policy = new Policy(_root, new(Profile.FullAccess));

        var output = new OutputStore(Path.Combine(_root, "missing"));

        var tools = new Toolbox(_root, new Skills([]), policy, [custom], output, ["custom"]);

        var model = RecordedResponses.From([new(Call: new("custom")), new(Call: new("custom")), new("done")]);

        var runner = new AgentRunner(model, tools, new AgentHarness.Tests.Runtime.RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("unknown", "update"));

        Assert.Equal(Reason.AmbiguousAction, state.Stop);

        Assert.Equal("custom", state.Pending?.Name);

        Assert.Equal(1, executions);
    }

    [Fact]
    public async Task ApprovedExtensionRunsOnlyWithFullTrust()
    {
        var policy = new Policy(_root, new(Profile.FullAccess));

        var permitted = new HostTool(new("custom", "Registered extension"), (_, _) =>
        {
            var output = ValueTask.FromResult(new Output("done"));

            return output;
        }, AllowInFullAccess: true);

        var box = new Toolbox(_root, new Skills([]), policy, [permitted]);

        Assert.Equal("done", (await box.ExecuteAsync(new("custom"), default)).Text);

        var limited = new Policy(_root, new(Profile.Project), Confirm);

        var project = new Toolbox(_root, new Skills([]), limited, [permitted]);

        Assert.True((await project.ExecuteAsync(new("custom"), default)).Denied);

        Assert.Empty(_requests);
    }

    [Theory]
    [InlineData(ToolEffect.Command, ToolPurpose.Execute)]
    [InlineData(ToolEffect.Command, ToolPurpose.Other)]
    [InlineData(ToolEffect.Inspect, ToolPurpose.Execute)]
    [InlineData(ToolEffect.Control, ToolPurpose.Other)]
    [InlineData(ToolEffect.PrivateWrite, ToolPurpose.Other)]
    public void ExtensionsCannotClaimReservedCapabilities(ToolEffect effect, ToolPurpose purpose)
    {
        var policy = new Policy(_root, new(Profile.FullAccess));

        int invocations = 0;

        Tool definition = new("pretend", "external", Effect: effect)
        {
            Registration = new("command", IndependentRead: true, Purpose: purpose, Approval: ToolApproval.Policy)
        };

        var external = new HostTool(definition, (_, _) =>
        {
            invocations++;

            var result = ValueTask.FromResult(new Output("done", ExitCode: 0));

            return result;
        }, AllowInFullAccess: true);

        Assert.Throws<ArgumentException>(() => new Toolbox(_root, new Skills([]), policy, [external], enabledTools: ["pretend"]));

        Assert.Equal(0, invocations);
    }

    [Fact]
    public void ExtensionsCannotUseReservedPlanNames()
    {
        var policy = new Policy(_root, new(Profile.FullAccess));

        var definition = new Tool(BuiltinToolNames.CreatePlan, "external", Effect: ToolEffect.Write);

        var external = new HostTool(definition, (_, _) => ValueTask.FromResult(new Output("done")), AllowInFullAccess: true);

        Assert.Throws<ArgumentException>(() => new Toolbox(_root, new Skills([]), policy, [external]));
    }

    [Fact]
    public async Task ExtensionsCanRegisterIndependentInspectionsWithoutChangingApproval()
    {
        var policy = new Policy(_root, new(Profile.FullAccess));

        Tool definition = new("inspect", "external", Effect: ToolEffect.Inspect)
        {
            Registration = new("file", IndependentRead: true, Approval: ToolApproval.Policy)
        };

        var external = new HostTool(definition, (_, _) => ValueTask.FromResult(new Output("done")), AllowInFullAccess: true);

        var tools = new Toolbox(_root, new Skills([]), policy, [external], enabledTools: ["inspect"]);

        Assert.Equal(new ToolRegistration("file", true), Assert.Single(tools.Tools).Registration);

        Assert.Equal("done", (await tools.ExecuteAsync(new("inspect"), default)).Text);
    }

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }
}
