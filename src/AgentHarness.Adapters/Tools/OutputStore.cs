using System.Text;
using AgentHarness.Domain;
using AgentHarness.Adapters.Security;
using AgentHarness.Protocol;

namespace AgentHarness.Adapters.Tools;

/// <summary>Stores large outputs privately and serves bounded pages to the model.</summary>
public sealed class OutputStore(string? session = null, int pageSize = 1800)
{
    private readonly Dictionary<string, string> _outputs = [];

    /// <summary>Gets the session-specific page budget when hosted.</summary>
    public ToolBudget? Budget
    {
        get; init;
    }

    internal int PageSize => Budget?.PageSize ?? pageSize;

    internal async Task<Output> GetOutput(Call call, CancellationToken token)
    {
        var id = call.Require("id");

        if (!Guid.TryParseExact(id, "N", out _))
        {
            var getOutputResult = new Output("Invalid id.", OutputKind.Failure);

            return getOutputResult;
        }

        if (session == null && !_outputs.ContainsKey(id))
        {
            var outputMissing = new Output("Output not found.", OutputKind.Failure);

            return outputMissing;
        }

        string data;

        if (session == null)
        {
            data = _outputs[id];
        }
        else
        {
            data = await File.ReadAllTextAsync(Paths.Inside(session, id + ".txt"), token);
        }

        var sliceResult = Slice(call, data);

        return sliceResult;
    }

    internal async Task<Output> PrepareOutput(Output result, CancellationToken token)
    {
        bool commandResult = result.ExitCode != null || result.TimedOut;

        if (commandResult)
        {
            result = result with
            {
                Text = Wire.Encode(new
                {
                    result.ExitCode,
                    result.Stdout,
                    result.Stderr,
                    result.TimedOut,
                    result.Truncated
                })
            };
        }

        int minimum = 0;

        if (!commandResult && Budget == null)
        {
            minimum = 2400;
        }

        if (result.Text.Length <= Math.Max(minimum, PageSize))
        {
            return result;
        }

        var digest = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(result.Text));

        var reference = Convert.ToHexStringLower(digest.AsSpan(0, 16));

        if (session == null)
        {
            _outputs[reference] = result.Text;
        }
        else
        {
            await File.WriteAllTextAsync(Paths.Inside(session, reference + ".txt"), result.Text, token);
        }

        var preview = TextBudget.Clip(result.Text, PageSize);

        if (commandResult)
        {
            preview = CommandPreview(result);
        }

        var prepareOutputResult = result with
        {
            Text = preview,
            Reference = reference
        };

        return prepareOutputResult;
    }

    private static string StreamPreview(string text, int limit)
    {
        if (text.Length <= limit)
        {
            return text;
        }

        var preview = text[..(limit / 2)] + "…" + text[^(limit / 2)..];

        return preview;
    }

    private string CommandPreview(Output result)
    {
        int limit = Math.Max(1, PageSize / 2);

        string stdout = StreamPreview(result.Stdout ?? "", limit);

        string stderr = StreamPreview(result.Stderr ?? "", limit);

        var preview = Wire.Encode(new
        {
            result.ExitCode,
            Stdout = stdout,
            Stderr = stderr,
            result.TimedOut,
            result.Truncated,
            PreviewTruncated = true
        });

        return preview;
    }

    private Output Slice(Call call, string data)
    {
        int offset = int.Parse(call.Get("offset") ?? "0");

        if (offset < 0)
        {
            offset += data.Length;
        }

        var start = Math.Clamp(offset, 0, data.Length);

        int maximum = Math.Min(Budget?.PageSize ?? int.MaxValue, data.Length - start);

        var count = Math.Clamp(int.Parse(call.Get("limit") ?? "64000"), 0, maximum);

        var slicedOutput = new Output(data.Substring(start, count));

        return slicedOutput;
    }
}
