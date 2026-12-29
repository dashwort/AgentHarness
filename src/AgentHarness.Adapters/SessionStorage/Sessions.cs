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
    /// <summary>Performs folder.</summary>
    public string Folder(string id)
    {
        if (boundId != null && id != boundId)
        {
            throw new ArgumentException("This runtime belongs to a different session.", nameof(id));
        }

        if (!Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,80}\z"))
        {
            throw new ArgumentException("Invalid session ID.");
        }

        var sessionFolder = Directory.CreateDirectory(Paths.Inside(root, id)).FullName;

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

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(file, token));

        var rootElement = document.RootElement;

        if (!rootElement.TryGetProperty("format", out var format) || format.GetString() != "agentharness-run")
        {
            throw new InvalidDataException("Unsupported checkpoint format. Start a new run.");
        }

        var state = rootElement.GetProperty("state").Deserialize<State>(Wire.Json);

        if (state?.Request.Id != id)
        {
            throw new InvalidDataException("Session ID mismatch.");
        }

        return state;
    }

    /// <summary>Performs save asynchronously.</summary>

    public async ValueTask SaveAsync(State state, CancellationToken token)
    {
        var dir = Folder(state.Request.Id);

        var temp = Path.Combine(dir, Guid.NewGuid() + ".tmp");

        try
        {
            await File.WriteAllTextAsync(temp, Wire.Encode(new
            {
                format = "agentharness-run",
                state
            }), token);

            File.Move(temp, Paths.Inside(dir, "checkpoint.json"), true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
