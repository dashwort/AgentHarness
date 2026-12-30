using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using AgentHarness.Protocol;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class WorkspaceObservationTests : IWorkspaceGuard, IDisposable
{
    private readonly CancellationTokenSource _cancel = new();
    private int _observations;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyDeclaredChecksObserveInputsAndCancellationPreservesKnownResults(bool declared)
    {
        var model = new ScenarioModel(new(Call: new("run_command", """{"command":"test"}""")), new("done"));

        var tools = new RunnerCounter
        {
            Tools = [new("run_command", "check", Initial: true, Effect: ToolEffect.Command)
            {
                Registration = new("command", Purpose: ToolPurpose.Execute)
            }]
        };

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol)) { Workspace = this };

        var request = new Request("run", "check");

        if (declared)
        {
            request = request with
            {
                Requirements = [new("test")]
            };
        }

        var state = await runner.RunAsync(request, _cancel.Token);

        Assert.Equal(declared ? Reason.Cancelled : Reason.Completed, state.Stop);

        Assert.Equal(declared ? 2 : 0, _observations);

        var evidence = Assert.Single(state.Evidence);

        Assert.Equal(ToolResultCode.Success, evidence.Result);

        Assert.Null(evidence.After);

        Assert.Null(state.Pending);
    }

    public IDisposable TryAcquire()
    {
        var lease = new MemoryStream();

        return lease;
    }

    public ValueTask<WorkspaceSnapshot?> ObserveAsync(CancellationToken token)
    {
        if (++_observations == 2)
        {
            _cancel.Cancel();

            token.ThrowIfCancellationRequested();
        }

        var result = ValueTask.FromResult<WorkspaceSnapshot?>(new(WorkspaceSnapshot.CurrentScope, new string('a', 64), DateTimeOffset.UtcNow));

        return result;
    }

    public void Dispose() => _cancel.Dispose();
}
