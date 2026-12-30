using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Domain;

namespace AgentHarness.Composition;

/// <summary>Opens checkpoints without providers, workspace tools or task resources.</summary>
public sealed class SessionArchive(string home)
{
    private readonly Sessions _store = new(Path.Combine(home, "runs"));

    /// <summary>Reads operator information about a current or legacy session.</summary>
    public ValueTask<SessionInspection> InspectAsync(string id, CancellationToken token = default)
    {
        var result = _store.InspectAsync(id, token);

        return result;
    }

    /// <summary>Copies a closed direct answer to an unused session identifier.</summary>
    public ValueTask<SessionInspection> CopyAsync(string id, string destination, CancellationToken token = default)
    {
        var result = _store.CopyAsync(id, destination, token);

        return result;
    }
}
