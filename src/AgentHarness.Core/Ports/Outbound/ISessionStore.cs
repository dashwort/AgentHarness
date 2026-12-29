using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Ports.Outbound;

/// <summary>Persists and leases agent sessions.</summary>
public interface ISessionStore
{
    /// <summary>Loads the requested item.</summary>
    ValueTask<State?> LoadAsync(string id, CancellationToken token);

    /// <summary>Saves the current session state.</summary>
    ValueTask SaveAsync(State state, CancellationToken token);

    /// <summary>Acquires a session lease.</summary>
    ValueTask<IAsyncDisposable> LeaseAsync(string id, CancellationToken token);
}
