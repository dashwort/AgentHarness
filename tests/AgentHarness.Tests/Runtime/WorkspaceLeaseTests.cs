using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Composition;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using System.Diagnostics;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class WorkspaceLeaseTests : IDisposable
{
    private const string ChildRoot = "AH_TEST_PROJECT_LEASE";

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    private static readonly Delta Write = new(Call: new(BuiltinToolNames.WriteFile, """{"path":"marker","content":"changed"}"""));

    public void Dispose() => _root.Delete(true);

    private static RuntimeOptions Options(string project, string home)
    {
        var options = new RuntimeOptions(project, home, new(Profile.Project), new(), []);

        return options;
    }

    [Fact]
    public void DevicePathAliasesCannotAcquireALease()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string extended = @"\\?\" + _root.FullName;

        Assert.Throws<UnauthorizedAccessException>(() =>
        {
            using var lease = new ProjectWorkspace(extended).TryAcquire();
        });
    }

    [Fact]
    public async Task WriterProcess()
    {
        if (Environment.GetEnvironmentVariable(ChildRoot) is not string folder)
        {
            return;
        }

        var settings = Options(Path.Combine(folder, "project", "child"), Path.Combine(folder, "first"));

        var model = new ScenarioModel(Write, new("done"));

        var observer = new WaitingObserver(folder);

        await using var runtime = await new RuntimeFactory(settings).ComposeAsync("first", model, default, observer);

        await runtime.Runner.RunAsync(new("first", "Write"));
    }

    [Fact]
    public async Task RejectsOverlappingRootsAcrossProcessesAndReleasesOnCrash()
    {
        string project = _root.CreateSubdirectory("project").FullName;

        string child = _root.CreateSubdirectory("project/child").FullName;

        string nested = _root.CreateSubdirectory("project/child/nested").FullName;

        string sibling = _root.CreateSubdirectory("project/sibling").FullName;

        using var process = LaunchWriter();

        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));

            while (!File.Exists(Path.Combine(_root.FullName, "ready")))
            {
                Assert.False(process.HasExited);

                await Task.Delay(50, deadline.Token);
            }

            await AssertBlocked(project, "ancestor");

            await AssertBlocked(Path.Combine(child, "..", "child"), "same");

            await AssertBlocked(nested, "descendant");

            if (OperatingSystem.IsWindows())
            {
                await AssertBlocked(child.ToUpperInvariant() + "\\", "casing");
            }

            await AssertWritable(sibling, "sibling");

            await AssertReadAndPrivateNote(child);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }

            await process.WaitForExitAsync();
        }

        await AssertWritable(child, "fresh");
    }

    [Fact]
    public async Task HiddenWriteCannotBlockOrInvalidateVerification()
    {
        using var lease = new ProjectWorkspace(_root.FullName).TryAcquire();

        var model = new ScenarioModel(new(Call: new("hidden")), new("done"));

        var tools = new RunnerCounter { Tools = [new("hidden", "write", Effect: ToolEffect.Write)] };

        var protocol = new Protocol.JsonModelProtocol();

        var runner = new Application.AgentRunner(model, tools, new RunnerStore(), protocol, new Application.ContextManager(protocol))
        {
            Workspace = new ProjectWorkspace(_root.FullName)
        };

        var result = await runner.RunAsync(new("read", "Inspect"));

        Assert.Equal(Reason.Completed, result.Stop);

        Assert.Equal(0, tools.Count);

        Assert.Equal(ToolEffect.Control, Assert.Single(result.Evidence).Effect);
    }

    [Fact]
    public async Task UnregisteredCallDoesNotContendWithWriter()
    {
        var settings = Options(_root.CreateSubdirectory("project").FullName, _root.CreateSubdirectory("home").FullName);

        using var lease = new ProjectWorkspace(settings.Workspace).TryAcquire();

        var model = new ScenarioModel(new(Call: new("typo")), new("done"));

        await using var runtime = await new RuntimeFactory(settings).ComposeAsync("read", model, default);

        var result = await runtime.Runner.RunAsync(new("read", "Inspect"));

        Assert.Equal(Reason.Completed, result.Stop);

        Assert.Equal(ToolResultCode.InvalidArguments, Assert.Single(result.Evidence).Result);
    }

    [Fact]
    public async Task CancellationReleasesLeaseAfterRecordingKnownResult()
    {
        var workspace = _root.CreateSubdirectory("cancel").FullName;

        using var cancel = new CancellationTokenSource();

        var observer = new ResultObserver(() => cancel.Cancel());

        var settings = Options(workspace, _root.CreateSubdirectory("home").FullName);

        var model = new ScenarioModel(Write, new("done"));

        await using var runtime = await new RuntimeFactory(settings).ComposeAsync("cancel", model, default, observer);

        var result = await runtime.Runner.RunAsync(new("cancel", "Write"), cancel.Token);

        Assert.Equal(Reason.Cancelled, result.Stop);

        Assert.Equal(ToolResultCode.Success, Assert.Single(result.Evidence).Result);

        using var lease = new ProjectWorkspace(workspace).TryAcquire();

        Assert.NotNull(lease);
    }

    private async Task AssertBlocked(string workspace, string id)
    {
        var settings = Options(workspace, _root.CreateSubdirectory("second").FullName);

        var model = new ScenarioModel(Write, new("done"));

        await using var runtime = await new RuntimeFactory(settings).ComposeAsync(id, model, default);

        var result = await runtime.Runner.RunAsync(new(id, "Write"));

        Assert.Equal(Reason.WorkspaceBusy, result.Stop);

        Assert.Null(result.Pending);

        Assert.Empty(result.Evidence);

        Assert.False(File.Exists(Path.Combine(workspace, "marker")));
    }

    private async Task AssertWritable(string workspace, string id)
    {
        var settings = Options(workspace, _root.CreateSubdirectory("second").FullName);

        var model = new ScenarioModel(Write, new("done"));

        await using var runtime = await new RuntimeFactory(settings).ComposeAsync(id, model, default);

        var result = await runtime.Runner.RunAsync(new(id, "Write"));

        Assert.Equal(Reason.Completed, result.Stop);

        Assert.True(File.Exists(Path.Combine(workspace, "marker")));
    }

    private async Task AssertReadAndPrivateNote(string workspace)
    {
        var settings = Options(workspace, _root.CreateSubdirectory("second").FullName) with
        {
            EnabledTools = [BuiltinToolNames.ListDirectory, BuiltinToolNames.WriteFile, TaskToolNames.Write]
        };

        var list = new Delta(Call: new(BuiltinToolNames.ListDirectory));

        var note = new Delta(Call: new(TaskToolNames.Write, """{"path":"note","content":"hello"}"""));

        var model = new ScenarioModel(list, note, new("done"));

        await using var runtime = await new RuntimeFactory(settings).ComposeAsync("read", model, default);

        var result = await runtime.Runner.RunAsync(new("read", "Take notes"));

        Assert.Equal(Reason.Completed, result.Stop);

        Assert.Equal(2, result.Evidence.Length);

        Assert.All(result.Evidence, item => Assert.Equal(ToolResultCode.Success, item.Result));
    }

    private Process LaunchWriter()
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "vstest", typeof(WorkspaceLeaseTests).Assembly.Location, "--Tests:WorkspaceLeaseTests.WriterProcess" }
        };

        start.Environment[ChildRoot] = _root.FullName;

        var child = Process.Start(start) ?? throw new IOException("Cannot start writer.");

        return child;
    }
}
