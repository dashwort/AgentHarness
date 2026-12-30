using AgentHarness.Adapters.Security;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Adapters.SessionStorage;

/// <summary>Coordinates writers across local hosts and snapshots declared check inputs.</summary>
public sealed class ProjectWorkspace(string root) : IWorkspaceGuard
{
    private readonly string _root = Paths.CanonicalRoot(root);

    /// <inheritdoc/>
    public IDisposable? TryAcquire()
    {
        var lease = WorkspaceLease.TryOpen(Paths.CanonicalRoot(_root));

        return lease;
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceSnapshot?> ObserveAsync(CancellationToken token)
    {
        try
        {
            var snapshot = await ProjectInputs.ReadAsync(Paths.CanonicalRoot(_root), token);

            return snapshot;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
