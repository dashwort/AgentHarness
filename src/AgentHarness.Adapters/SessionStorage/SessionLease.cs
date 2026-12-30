using AgentHarness.Adapters.Security;
using AgentHarness.Domain;

namespace AgentHarness.Adapters.SessionStorage;

internal sealed class SessionLease : IAsyncDisposable
{
    private readonly string _folder;
    private readonly FileStream _lock;
    private readonly SessionHistory _history;
    private readonly SemaphoreSlim _access = new(1, 1);

    private State? _previous;
    private byte[]? _checkpoint;
    private bool _failed;

    internal SessionLease(string id, string folder)
    {
        Id = id;

        _folder = folder;

        _lock = File.Open(Paths.Inside(folder, "lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);

        _history = new(folder, true);
    }

    internal string Id
    {
        get;
    }

    internal bool Loaded
    {
        get; private set;
    }

    internal bool Released
    {
        get; private set;
    }

    internal async ValueTask<State?> LoadAsync(CancellationToken token)
    {
        Enter(token);

        try
        {
            _checkpoint = await CheckpointFile.ReadAsync(_folder, token);

            _previous = await _history.RestoreAsync(_checkpoint, Id, token);

            Loaded = true;

            return _previous;
        }
        catch
        {
            _failed = true;

            throw;
        }
        finally
        {
            _access.Release();
        }
    }

    private void Enter(CancellationToken token)
    {
        if (!_access.Wait(0, token))
        {
            throw new InvalidOperationException("Another session operation is in progress.");
        }

        if (_failed || Released)
        {
            _access.Release();

            throw new InvalidOperationException("Reopen the session before writing.");
        }
    }

    internal async ValueTask SaveAsync(State state, CancellationToken token)
    {
        Enter(token);

        try
        {
            EvidenceRules.ValidateStored(state);

            await CheckPrevious(token);

            var additions = Prepare(state);

            if (state.Revision == _previous?.Revision)
            {
                if (additions.Length != 0 || !_history.Snapshot(state).AsSpan().SequenceEqual(_checkpoint))
                {
                    throw new InvalidDataException("Conflicting session data at the same revision.");
                }

                return;
            }

            token.ThrowIfCancellationRequested();

            Commit(state, additions);
        }
        finally
        {
            _access.Release();
        }
    }

    private async Task CheckPrevious(CancellationToken token)
    {
        var current = await CheckpointFile.ReadAsync(_folder, token);

        bool changed = (current == null) != (_checkpoint == null);

        if (changed || !current.AsSpan().SequenceEqual(_checkpoint))
        {
            throw new InvalidDataException("Checkpoint changed outside this session. Reopen before continuing.");
        }

        _history.CheckLength();
    }

    private byte[] Prepare(State state)
    {
        if (_previous == null)
        {
            bool empty = state.History.IsEmpty && state.Evidence.IsEmpty && state.Recoveries.IsEmpty;

            if (!empty || state.Revision != 0)
            {
                throw new InvalidDataException("Save the initial session before recording any work.");
            }

            byte[] emptyLine = [];

            return emptyLine;
        }

        if (state.Revision < _previous.Revision)
        {
            throw new InvalidDataException("Session revision must advance.");
        }

        var bytes = HistoryLine.Encode(_previous, state);

        return bytes;
    }

    private void Commit(State state, byte[] additions)
    {
        // Once append starts, finish publishing or require a fresh load under a new lease.
        _failed = true;

        var bytes = _history.Append(state, additions);

        CheckpointFile.Publish(_folder, bytes, _checkpoint != null);

        _checkpoint = bytes;

        _previous = state;

        _failed = false;
    }

    public async ValueTask DisposeAsync()
    {
        await _access.WaitAsync();

        try
        {
            _history.Dispose();
        }
        finally
        {
            _lock.Dispose();

            Released = true;

            _checkpoint = null;

            _previous = null;

            _access.Release();
        }
    }
}
