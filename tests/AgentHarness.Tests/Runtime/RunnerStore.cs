using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

class RunnerStore : ISessionStore
{
    public Action<State>? BeforeSave;

    public State? State;

    public State? FirstDeniedCheckpoint;

    public ValueTask<IAsyncDisposable> LeaseAsync(string id, CancellationToken token)
    {
        // The in-memory test store needs no file lock.
        var lease = ValueTask.FromResult<IAsyncDisposable>(new MemoryStream());

        return lease;
    }

    public ValueTask<State?> LoadAsync(string id, CancellationToken token)
    {
        ValueTask<State?> returnValue = ValueTask.FromResult(State);

        return returnValue;
    }

    public ValueTask SaveAsync(State state, CancellationToken token)
    {
        BeforeSave?.Invoke(state);

        if (state.Metrics.Denials > 0)
        {
            FirstDeniedCheckpoint ??= state;
        }

        State = state;

        return ValueTask.CompletedTask;
    }
}
