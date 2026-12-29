using System.Text.Json;
using System.Text.RegularExpressions;
using AgentHarness.Adapters.Security;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Adapters.SessionStorage;

/// <summary>Provides sessions for the agent runtime.</summary>
public sealed class Sessions(string root) : ISessionStore, IExecutionObserver
{
    /// <summary>Performs folder.</summary>
    public string Folder(string id)
    {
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

        var state = JsonSerializer.Deserialize<State>(await File.ReadAllTextAsync(file, token), Wire.Json);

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
            await File.WriteAllTextAsync(temp, Wire.Encode(state), token);

            File.Move(temp, Paths.Inside(dir, "checkpoint.json"), true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>Performs observe asynchronously.</summary>

    public async ValueTask ObserveAsync(Event item, CancellationToken token)
    {
        // Keep raw content out of telemetry. The private checkpoint holds resumable state.
        var detail = Regex.Replace(item.Detail, @"(?i)(sk-|bearer |token[=:]|password[=:])\S+", "[redacted]");

        if (item.Kind is "delta" or "reasoning_summary")
        {
            detail = $"[{item.Detail.Length} chars]";
        }

        await File.AppendAllTextAsync(Paths.Inside(Folder(item.Session), "trace.jsonl"), Wire.Encode(new
        {
            at = DateTimeOffset.UtcNow,
            item.Kind,
            detail
        }) + "\n", token);
    }
}
