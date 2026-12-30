using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

internal sealed class WorkspaceRun(IWorkspaceGuard? guard) : IDisposable
{
    private IDisposable? _writer;

    internal async ValueTask<Operation?> PrepareAsync(State state, Operation intent, CancellationToken token)
    {
        bool local = intent.Effect is ToolEffect.Inspect or ToolEffect.Control or ToolEffect.PrivateWrite;

        if (guard == null || local)
        {
            return intent;
        }

        token.ThrowIfCancellationRequested();

        _writer ??= guard.TryAcquire();

        if (_writer == null)
        {
            return null;
        }

        if (!Declared(state, intent))
        {
            return intent;
        }

        var observed = intent with
        {
            Before = await guard.ObserveAsync(token)
        };

        return observed;
    }

    private static bool Declared(State state, Operation intent)
    {
        bool command = intent.Effect == ToolEffect.Command && intent.Capability == nameof(ToolPurpose.Execute);

        bool declared = command && state.Request.Requirements.Any(item => item.Command == intent.Resource);

        return declared;
    }

    internal async ValueTask<ActionObserved> ObserveAsync(State state, ActionObserved fact, CancellationToken token)
    {
        if (guard == null || state.PendingOperation is not Operation intent || !Declared(state, intent))
        {
            return fact;
        }

        WorkspaceSnapshot? after = null;

        try
        {
            token.ThrowIfCancellationRequested();

            after = await guard.ObserveAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The tool already returned. Save its receipt without claiming a stable project.
        }

        var observation = fact.Observation with
        {
            Before = intent.Before,
            After = after
        };

        var result = fact with
        {
            Observation = observation
        };

        return result;
    }

    internal async ValueTask<WorkspaceSnapshot?> FinalAsync(State state, Reason reason, CancellationToken token)
    {
        if (guard == null || reason != Reason.Completed || !CompletionEvaluator.NeedsFinalObservation(state))
        {
            return null;
        }

        var observation = await guard.ObserveAsync(token);

        return observation;
    }

    public void Dispose() => _writer?.Dispose();
}
