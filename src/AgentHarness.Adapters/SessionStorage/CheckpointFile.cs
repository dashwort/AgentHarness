using AgentHarness.Adapters.Security;
using AgentHarness.Domain;
using AgentHarness.Protocol;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace AgentHarness.Adapters.SessionStorage;

internal static class CheckpointFile
{
    internal const string Format = "agentharness-run-v4";

    private static readonly JsonSerializerOptions Options = new(Wire.Checkpoints)
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { ProjectState } }
    };

    private static void ProjectState(JsonTypeInfo type)
    {
        if (type.Type != typeof(State))
        {
            return;
        }

        foreach (var property in type.Properties.ToArray())
        {
            bool log = property.Name is "history" or "evidence" or "recoveries";

            if (log)
            {
                // History is a constructor parameter but its value comes from the committed log.
                property.IsRequired = false;

                property.ShouldSerialize = (_, _) => false;
            }
            else if (property.Set == null)
            {
                type.Properties.Remove(property);
            }
            else
            {
                property.IsRequired = true;
            }
        }
    }

    internal static async ValueTask<byte[]?> ReadAsync(string folder, CancellationToken token)
    {
        var file = Paths.Inside(folder, "checkpoint.json");

        try
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            var bytes = new byte[checked((int)stream.Length)];

            await stream.ReadExactlyAsync(bytes, token);

            return bytes;
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal static (State Snapshot, long Length, string Digest) Decode(byte[] bytes, string id)
    {
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false });

        var root = document.RootElement;

        bool tagged = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("format", out _);

        if (!tagged || !root.GetProperty("format").ValueEquals(Format))
        {
            throw new InvalidDataException("Unsupported checkpoint format. Start a new run.");
        }

        var snapshot = root.GetProperty("state");

        if (snapshot.TryGetProperty("history", out _) || snapshot.TryGetProperty("evidence", out _) ||
            snapshot.TryGetProperty("recoveries", out _))
        {
            throw new InvalidDataException("History belongs in the session log.");
        }

        var state = snapshot.Deserialize<State>(Options);

        if (state?.Request?.Id != id || state.Revision < 0)
        {
            throw new InvalidDataException("Invalid checkpoint identity or revision.");
        }

        long length = root.GetProperty("committedHistoryBytes").GetInt64();

        var digest = root.GetProperty("historySha256").GetString();

        if (length < 0 || digest is not { Length: 64 })
        {
            throw new InvalidDataException("Invalid history offset or digest.");
        }

        var checkpoint = (state, length, digest);

        return checkpoint;
    }

    internal static byte[] Encode(State state, long length, IncrementalHash hash)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            format = Format,
            committedHistoryBytes = length,
            historySha256 = Convert.ToHexStringLower(hash.GetCurrentHash()),
            state
        }, Options);

        return bytes;
    }

    internal static void Publish(string folder, byte[] bytes, bool replace)
    {
        var destination = Paths.Inside(folder, "checkpoint.json");

        var temp = Paths.Inside(folder, Guid.NewGuid() + ".tmp");

        try
        {
            using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);

                stream.Flush(true);
            }

            Rename(temp, destination, replace);
        }
        catch
        {
            TryDelete(temp);

            throw;
        }
    }

    private static void Rename(string temp, string destination, bool replace)
    {
        // Windows may deny replacement briefly while an inspection holds the old file open.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temp, destination, replace);

                return;
            }
            catch (IOException error) when (attempt < 4 && OperatingSystem.IsWindows() && (error.HResult & 0xffff) == 32)
            {
                Thread.Sleep(1 << (2 * attempt));
            }
            catch (UnauthorizedAccessException) when (attempt < 4 && OperatingSystem.IsWindows())
            {
                Thread.Sleep(1 << (2 * attempt));
            }
        }
    }

    private static void TryDelete(string temp)
    {
        try
        {
            File.Delete(temp);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Preserve the commit error. Orphaned temporary files are never read.
        }
    }
}
