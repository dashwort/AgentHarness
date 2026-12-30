using AgentHarness.Domain;

namespace AgentHarness.Ports.Outbound;

/// <summary>Coordinates cooperating writers and observes project inputs.</summary>
public interface IWorkspaceGuard
{
    /// <summary>Acquires a nonblocking writer lease or returns null on contention.</summary>
    IDisposable? TryAcquire();

    /// <summary>Observes inputs or returns null if they cannot be read reliably.</summary>
    ValueTask<WorkspaceSnapshot?> ObserveAsync(CancellationToken token);
}
