using AgentHarness.Domain;

namespace AgentHarness.Ports.Outbound;

/// <summary>Persists and leases agent sessions.</summary>
public interface ISessionStore
{
    /// <summary>Loads a session or returns null when absent. The first load under a lease establishes the writer baseline.</summary>
    ValueTask<State?> LoadAsync(string id, CancellationToken token);

    /// <summary>Saves an append-only continuation of the loaded session under its exclusive lease. Save a new session before its first action.</summary>
    ValueTask SaveAsync(State state, CancellationToken token);

    /// <summary>Acquires the exclusive writer lease. Load the session before saving and serialize all writes.</summary>
    ValueTask<IAsyncDisposable> LeaseAsync(string id, CancellationToken token);
}
