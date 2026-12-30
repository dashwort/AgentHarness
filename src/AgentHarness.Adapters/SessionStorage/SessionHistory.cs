using AgentHarness.Adapters.Security;
using AgentHarness.Domain;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace AgentHarness.Adapters.SessionStorage;

internal sealed class SessionHistory(string folder, bool writing) : IDisposable
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    private FileStream? _stream;
    private long _committed;

    private string Path => Paths.Inside(folder, "history.jsonl");

    internal async ValueTask<State?> RestoreAsync(byte[]? bytes, string id, CancellationToken token)
    {
        if (bytes == null)
        {
            RequireAbsent();

            return null;
        }

        try
        {
            var checkpoint = CheckpointFile.Decode(bytes, id);

            var state = await ReadAsync(checkpoint.Snapshot, checkpoint.Length, checkpoint.Digest, token);

            return state;
        }
        catch (Exception error) when (IsInvalid(error))
        {
            throw new InvalidDataException("Invalid checkpoint or session history.", error);
        }
    }

    private static bool IsInvalid(Exception error)
    {
        bool format = error is JsonException or FormatException;

        bool malformed = format || error is InvalidOperationException or KeyNotFoundException;

        return malformed;
    }

    private void RequireAbsent()
    {
        try
        {
            File.GetAttributes(Path);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return;
        }

        throw new InvalidDataException("Found session history without a checkpoint.");
    }

    private async Task<State> ReadAsync(State state, long length, string digest, CancellationToken token)
    {
        _stream = OpenExisting();

        _committed = length;

        CheckLength();

        var messages = ImmutableArray.CreateBuilder<Message>();

        var evidence = ImmutableArray.CreateBuilder<Evidence>();

        var recoveries = ImmutableArray.CreateBuilder<RecoveryDecision>();

        await foreach (var line in ReadLines(_stream, state.Revision, token))
        {
            messages.AddRange(line.History);

            evidence.AddRange(line.Evidence);

            recoveries.AddRange(line.Recoveries);
        }

        if (Convert.ToHexStringLower(_hash.GetCurrentHash()) != digest)
        {
            throw new InvalidDataException("Session history checksum mismatch.");
        }

        var restored = SessionTransitions.Restore(state, messages.ToImmutable(), evidence.ToImmutable(), recoveries.ToImmutable());

        return restored;
    }

    private FileStream OpenExisting()
    {
        try
        {
            var access = writing ? FileAccess.ReadWrite : FileAccess.Read;

            const FileShare readers = FileShare.ReadWrite | FileShare.Delete;

            var share = writing ? FileShare.Read : readers;

            var stream = File.Open(Path, FileMode.Open, access, share);

            return stream;
        }
        catch (FileNotFoundException error)
        {
            throw new InvalidDataException("Missing session history.", error);
        }
    }

    private async IAsyncEnumerable<HistoryLine> ReadLines(FileStream stream, long revision,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        long remaining = _committed;

        long last = 0;

        var block = new byte[65536];

        using var buffer = new MemoryStream();

        while (remaining > 0)
        {
            int size = (int)Math.Min(remaining, block.Length);

            await stream.ReadExactlyAsync(block.AsMemory(0, size), token);

            remaining -= size;

            _hash.AppendData(block, 0, size);

            int start = 0;

            int end;

            while ((end = Array.IndexOf(block, (byte)'\n', start, size - start)) >= 0)
            {
                buffer.Write(block, start, end - start);

                var line = HistoryLine.Decode(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), last, revision);

                last = line.Revision;

                yield return line;

                buffer.SetLength(0);

                start = end + 1;
            }

            buffer.Write(block, start, size - start);
        }

        if (buffer.Length != 0)
        {
            throw new InvalidDataException("The committed history ends inside a record.");
        }
    }

    internal void CheckLength()
    {
        if (_stream != null && _stream.Length < _committed)
        {
            throw new InvalidDataException("Truncated session history.");
        }
    }

    internal byte[] Append(State state, byte[] additions)
    {
        if (_stream == null)
        {
            _stream = File.Open(Path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);

            _stream.Flush(true);
        }

        if (additions.Length > 0)
        {
            if (_stream.Length > _committed)
            {
                _stream.SetLength(_committed);
            }

            _stream.Position = _committed;

            _stream.Write(additions);

            _stream.WriteByte((byte)'\n');

            _stream.Flush(true);

            _hash.AppendData(additions);

            _hash.AppendData("\n"u8);

            _committed += additions.LongLength + 1;
        }

        var bytes = Snapshot(state);

        return bytes;
    }

    internal byte[] Snapshot(State state)
    {
        var bytes = CheckpointFile.Encode(state, _committed, _hash);

        return bytes;
    }

    public void Dispose()
    {
        _hash.Dispose();

        _stream?.Dispose();
    }
}
