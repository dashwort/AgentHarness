using System.Text.RegularExpressions;
using AgentHarness.Adapters.Security;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Adapters.SessionStorage;

/// <summary>Provides sessions for the agent runtime.</summary>
public sealed class Sessions(string root, string? boundId = null) : ISessionStore
{
    private readonly Lock _gate = new();
    private SessionLease? _writer;

    /// <summary>Opens the folder owned by this session.</summary>
    public string Folder(string id)
    {
        var folder = Directory.CreateDirectory(ResolveFolder(id)).FullName;

        return folder;
    }

    private string ResolveFolder(string id)
    {
        if (boundId != null && id != boundId)
        {
            throw new ArgumentException("This runtime belongs to a different session.", nameof(id));
        }

        if (!Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,80}\z"))
        {
            throw new ArgumentException("Invalid session ID.");
        }

        var sessionFolder = Paths.Inside(root, id);

        return sessionFolder;
    }

    /// <inheritdoc/>
    public ValueTask<IAsyncDisposable> LeaseAsync(string id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_writer is { Released: false })
            {
                throw new IOException("This session store already has a writer.");
            }

            _writer = new(id, Folder(id));

            var lease = ValueTask.FromResult<IAsyncDisposable>(_writer);

            return lease;
        }
    }

    /// <inheritdoc/>
    public ValueTask<State?> LoadAsync(string id, CancellationToken token)
    {
        var writer = _writer;

        if (writer is { Released: false, Loaded: false } && writer.Id == id)
        {
            var baseline = writer.LoadAsync(token);

            return baseline;
        }

        var snapshot = ReadAsync(id, token);

        return snapshot;
    }

    /// <inheritdoc/>
    public ValueTask SaveAsync(State state, CancellationToken token)
    {
        var writer = _writer;

        if (writer is not { Released: false, Loaded: true } || writer.Id != state.Request.Id)
        {
            throw new InvalidOperationException("Lease and load this session before saving.");
        }

        var save = writer.SaveAsync(state, token);

        return save;
    }

    /// <summary>Reads a saved session without modifying the writer or the session files.</summary>
    public async ValueTask<SessionInspection> InspectAsync(string id, CancellationToken token)
    {
        var state = await ReadAsync(id, token) ?? throw new FileNotFoundException("Missing session.");

        var summary = new SessionInspection(CheckpointFile.Format, id, state.Revision, state.Stop, state.Outcome,
            state.PendingOperation, state.Pending?.Name, state.AllowedRecovery, state.RequiresWorkspaceReview,
            state.Plan, state.CanResume);

        return summary;
    }

    private async ValueTask<State?> ReadAsync(string id, CancellationToken token)
    {
        string folder = ResolveFolder(id);

        var checkpoint = await CheckpointFile.ReadAsync(folder, token);

        using var history = new SessionHistory(folder, false);

        var state = await history.RestoreAsync(checkpoint, id, token);

        return state;
    }
}
