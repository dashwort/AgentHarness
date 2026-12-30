using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

internal sealed class SessionCheckpoint(State initial, ISessionStore store, ISessionResources? resources, WorkspaceRun workspace)
{
    internal WorkspaceRun Workspace { get; } = workspace;

    internal State Current { get; private set; } = initial;

    internal void Apply(SessionFact fact)
    {
        if (fact is ActionObserved result)
        {
            fact = result with
            {
                Snapshot = resources?.Snapshot
            };
        }

        Current = SessionTransitions.Apply(Current, fact);
    }

    internal Limits Limits { get; } = initial.Request.Limits ?? new();

    internal CancellationToken Token
    {
        get; set;
    }

    internal int RequestedCursor
    {
        get; set;
    }

    internal async ValueTask SaveAsync(CancellationToken token)
    {
        await store.SaveAsync(Current, token);
    }
}
