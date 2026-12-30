using AgentHarness.Adapters.Security;
using AgentHarness.Domain;
using AgentHarness.Protocol;
using AgentHarness.Ports.Outbound;
using System.Threading.Channels;

namespace AgentHarness.Adapters.SessionStorage;

/// <summary>Writes bounded diagnostic metadata without retaining prompts, arguments or model output.</summary>
public sealed class SessionTrace : IExecutionObserver, IAsyncDisposable
{
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(256);

    private readonly Task _writer;

    /// <summary>Starts a single writer for the session folder.</summary>
    public SessionTrace(string folder)
    {
        _writer = WriteAsync(folder);
    }

    /// <inheritdoc/>
    public ValueTask ObserveAsync(Event item, CancellationToken token)
    {
        var line = Wire.Encode(new
        {
            item.At,
            item.Kind,
            Characters = item.Detail.Length,
            item.Metrics,
            item.AdmittedOutput,
            item.ModelFinish
        });

        if (!_queue.Writer.TryWrite(line))
        {
            throw new IOException("Trace unavailable or queue full.");
        }

        return ValueTask.CompletedTask;
    }

    private async Task WriteAsync(string folder)
    {
        try
        {
            while (await _queue.Reader.WaitToReadAsync())
            {
                var lines = new List<string>();

                while (lines.Count < 64 && _queue.Reader.TryRead(out var line))
                {
                    lines.Add(line);
                }

                await File.AppendAllLinesAsync(Paths.Inside(folder, "trace.jsonl"), lines);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _queue.Writer.TryComplete(error);
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _queue.Writer.TryComplete();

        await _writer;
    }
}
