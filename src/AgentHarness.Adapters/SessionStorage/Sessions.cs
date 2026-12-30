using AgentHarness.Protocol;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentHarness.Adapters.Security;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Adapters.SessionStorage;

/// <summary>Provides sessions for the agent runtime.</summary>
public sealed class Sessions(string root, string? boundId = null) : ISessionStore
{
    private const string Current = "agentharness-run-v2";

    private const string Legacy = "agentharness-run";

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

    /// <summary>Performs lease asynchronously.</summary>

    public ValueTask<IAsyncDisposable> LeaseAsync(string id, CancellationToken token)
    {
        ValueTask<IAsyncDisposable> returnValue = ValueTask.FromResult<IAsyncDisposable>(File.Open(Paths.Inside(Folder(id), "lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None));

        return returnValue;
    }

    /// <summary>Performs load asynchronously.</summary>

    public async ValueTask<State?> LoadAsync(string id, CancellationToken token)
    {
        var file = Paths.Inside(Folder(id), "checkpoint.json");

        if (!File.Exists(file))
        {
            return null;
        }

        var (state, _) = await Read(id, false, token);

        return state;
    }

    /// <summary>Reads a known checkpoint without creating files, acquiring a write lease or starting a model.</summary>
    public async ValueTask<SessionInspection> InspectAsync(string id, CancellationToken token)
    {
        var (state, format) = await Read(id, true, token);

        bool current = format == Current;

        IReadOnlyList<RecoveryAction> available = Array.Empty<RecoveryAction>();

        if (current)
        {
            available = state.AllowedRecovery;
        }

        var summary = new SessionInspection(format, id, current ? state.Revision : null, state.Stop, state.Outcome,
            state.PendingOperation, state.Pending?.Name, available, state.RequiresWorkspaceReview);

        return summary;
    }

    /// <summary>Creates a new session for a safe legacy answer. Preserves the original and rejects collisions.</summary>
    public async ValueTask<SessionInspection> CopyAsync(string id, string destination, CancellationToken token)
    {
        var (state, format) = await Read(id, true, token);

        if (format != Legacy)
        {
            throw new InvalidDataException("Only legacy checkpoints can be copied.");
        }

        var copy = SessionTransitions.CopyLegacy(state, destination);

        EvidenceRules.ValidateStored(copy);

        if (Directory.Exists(ResolveFolder(destination)))
        {
            throw new IOException("Destination already exists.");
        }

        await using var lease = await LeaseAsync(destination, token);

        if (await LoadAsync(destination, token) != null)
        {
            throw new IOException("Destination already exists.");
        }

        await SaveAsync(copy, token);

        var inspection = await InspectAsync(destination, token);

        return inspection;
    }

    private async ValueTask<(State State, string Format)> Read(string id, bool inspect, CancellationToken token)
    {
        var file = Paths.Inside(ResolveFolder(id), "checkpoint.json");

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(file, token));

        var rootElement = document.RootElement;

        bool tagged = rootElement.TryGetProperty("format", out var format);

        bool known = tagged && format.ValueKind == JsonValueKind.String;

        string? version = null;

        if (known)
        {
            version = format.GetString();
        }

        bool legacy = version == Legacy && inspect;

        if (version != Current && !legacy)
        {
            throw new InvalidDataException("Unsupported checkpoint format. Start a new run.");
        }

        var state = rootElement.GetProperty("state").Deserialize<State>(Wire.Checkpoints);

        if (state?.Request.Id != id)
        {
            throw new InvalidDataException("Session ID mismatch.");
        }

        if (!legacy)
        {
            EvidenceRules.ValidateStored(state);
        }

        var result = (state, version!);

        return result;
    }

    /// <summary>Performs save asynchronously.</summary>

    public async ValueTask SaveAsync(State state, CancellationToken token)
    {
        EvidenceRules.ValidateStored(state);

        var dir = Folder(state.Request.Id);

        var destination = Paths.Inside(dir, "checkpoint.json");

        if (File.Exists(destination))
        {
            await Read(state.Request.Id, false, token);
        }

        var temp = Path.Combine(dir, Guid.NewGuid() + ".tmp");

        try
        {
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(new
            {
                format = Current,
                state
            }, Wire.Checkpoints), token);

            File.Move(temp, destination, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
