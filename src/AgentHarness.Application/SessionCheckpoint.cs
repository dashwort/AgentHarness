using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

internal sealed class SessionCheckpoint(State initial, ISessionStore store)
{
    internal State Current { get; set; } = initial;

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
