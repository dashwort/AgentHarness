using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using AgentHarness.Protocol;
using System.Diagnostics;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class CheckpointRestartTests : IToolSet, IDisposable
{
    private const string ChildRoot = "AH_TEST_CHECKPOINT_WRITER";

    private const string Id = "job";

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    private string Folder => Environment.GetEnvironmentVariable(ChildRoot) ?? _root.FullName;

    private string Marker => Path.Combine(Folder, "effects");

    private string History => Path.Combine(Folder, Id, "history.jsonl");

    private string Checkpoint => Path.Combine(Folder, Id, "checkpoint.json");

    string IToolSet.Summary => "fixture";

    IReadOnlyList<Tool> IToolRegistry.Tools
    {
        get;
    } =
    [
        new("preview", "inspect", Initial: true, Effect: ToolEffect.Inspect),
        new("count", "append", Initial: true, Effect: ToolEffect.Write)
    ];

    public void Dispose() => _root.Delete(true);

    async ValueTask<Output> IToolExecutor.ExecuteAsync(Call call, CancellationToken token)
    {
        if (call.Name == "preview")
        {
            var preview = new Output("ready");

            return preview;
        }

        await File.AppendAllTextAsync(Marker, "x", token);

        if (Environment.GetEnvironmentVariable(ChildRoot) != null)
        {
            await File.WriteAllTextAsync(Path.Combine(Folder, "ready"), "", token);

            await Task.Delay(TimeSpan.FromMinutes(1), token);
        }

        var interrupted = new Output("interrupted", OutputKind.Uncertain);

        return interrupted;
    }

    private AgentRunner Runner(ScenarioModel model)
    {
        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, this, new Sessions(Folder, Id), protocol, new ContextManager(protocol));

        return runner;
    }

    private Task<State> WriteOnce()
    {
        var model = new ScenarioModel(new(Call: new("preview")), new(Call: new("count")));

        var run = Runner(model).RunAsync(new(Id, "Write once"));

        return run;
    }

    [Fact]
    public async Task ChildWritesAndWaits()
    {
        if (Environment.GetEnvironmentVariable(ChildRoot) != null)
        {
            await WriteOnce();
        }
    }

    [Fact]
    public async Task ProcessDeathAfterEffectLeavesExactlyOnePendingOperation()
    {
        using var child = LaunchChild();

        Operation operation;

        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));

            while (!File.Exists(Path.Combine(Folder, "ready")))
            {
                Assert.False(child.HasExited);

                await Task.Delay(50, deadline.Token);
            }

            var live = await new Sessions(Folder).InspectAsync(Id, deadline.Token);

            operation = Assert.IsType<Operation>(live.PendingOperation);

            Assert.Equal("count", live.PendingTool);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(true);
            }

            await child.WaitForExitAsync();
        }

        await WaitForWriterRelease();

        await AssertPending(operation);

        Assert.Single(File.ReadAllLines(History));
    }

    private async Task WaitForWriterRelease()
    {
        var path = Path.Combine(Folder, Id, "lock");

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        while (true)
        {
            try
            {
                using var probe = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

                return;
            }
            catch (IOException exception) when (exception.HResult == unchecked((int)0x80070020))
            {
                await Task.Delay(50, deadline.Token);
            }
        }
    }

    private Process LaunchChild()
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "vstest", typeof(CheckpointRestartTests).Assembly.Location, "--Tests:CheckpointRestartTests.ChildWritesAndWaits" }
        };

        start.Environment[ChildRoot] = Folder;

        var child = Process.Start(start) ?? throw new IOException("Cannot start checkpoint writer.");

        return child;
    }

    private async Task AssertPending(Operation operation)
    {
        var model = new ScenarioModel(new Delta(Call: new("count")));

        var pending = await Runner(model).ResumeAsync(Id);

        Assert.Equal(Reason.AmbiguousAction, pending.Stop);

        Assert.Equal(operation, pending.PendingOperation);

        Assert.Equal("preview", Assert.Single(pending.Evidence).Tool);

        Assert.Empty(pending.Recoveries);

        Assert.Empty(model.Inputs);

        Assert.Equal("x", File.ReadAllText(Marker));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnpublishedReconciliationIsIgnoredUntilExplicitCommit(bool partial)
    {
        var pending = await WriteOnce();

        var operation = Assert.IsType<Operation>(pending.PendingOperation);

        var committed = File.ReadAllBytes(History);

        await StageInterruptedReconciliation(pending, partial);

        var abandoned = File.ReadAllBytes(History);

        var inspection = await new Sessions(Folder).InspectAsync(Id, default);

        Assert.Equal(operation, inspection.PendingOperation);

        await AssertPending(operation);

        Assert.Equal(abandoned, File.ReadAllBytes(History));

        var decision = new RecoveryDecision(RecoveryAction.Reconcile, "Verified").For(pending, "final");

        var completed = await Runner(new ScenarioModel(new Delta("done"))).RecoverAsync(Id, decision);

        Assert.Equal(Reason.Completed, completed.Stop);

        Assert.Equal(operation.Id, completed.Evidence[1].OperationId);

        Assert.Equal(2, completed.History.Length);

        Assert.True(File.ReadAllBytes(History).AsSpan().StartsWith(committed));

        Assert.Equal(2, File.ReadAllLines(History).Length);

        Assert.DoesNotContain("abandoned", File.ReadAllText(History));

        await AssertIdempotent(decision, completed.Revision);
    }

    private async Task StageInterruptedReconciliation(State pending, bool partial)
    {
        var checkpoint = File.ReadAllBytes(Checkpoint);

        var prefixLength = new FileInfo(History).Length;

        var store = new Sessions(Folder, Id);

        await using (await store.LeaseAsync(Id, default))
        {
            var current = await store.LoadAsync(Id, default);

            var decision = new RecoveryDecision(RecoveryAction.Reconcile, new string('z', 4096)).For(pending, "abandoned");

            var resolved = SessionTransitions.Apply(current!, new RecoveryRequested(decision, DateTimeOffset.UtcNow));

            await store.SaveAsync(resolved, default);
        }

        // Restore the last published checkpoint, leaving real bytes from an interrupted append.
        File.WriteAllBytes(Checkpoint, checkpoint);

        using var file = File.OpenWrite(History);

        Assert.True(file.Length > prefixLength);

        if (partial)
        {
            file.SetLength(prefixLength + (file.Length - prefixLength) / 2);
        }
    }

    private async Task AssertIdempotent(RecoveryDecision decision, long revision)
    {
        var model = new ScenarioModel();

        var runner = Runner(model);

        var bytes = File.ReadAllBytes(History);

        var replayed = await runner.RecoverAsync(Id, decision);

        Assert.Equal(revision, replayed.Revision);

        Assert.Equal(decision, Assert.Single(replayed.Recoveries));

        var conflict = decision with
        {
            Explanation = "Changed"
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RecoverAsync(Id, conflict));

        Assert.Empty(model.Inputs);

        Assert.Equal(bytes, File.ReadAllBytes(History));

        Assert.Equal("x", File.ReadAllText(Marker));
    }
}
