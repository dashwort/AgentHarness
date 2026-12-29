using System.Text;
using AgentHarness.Adapters.Models.Responses;
using System.Text.Json;
using AgentHarness.Domain;

namespace AgentHarness.Adapters.Models;

internal sealed class ChatResponse(Capabilities capabilities, bool ollama)
{
    internal string NormalizeLine(string line)
    {
        if (!capabilities.Streaming && IsIgnoredLine(line))
        {
            throw new InvalidDataException("Empty provider response.");
        }

        if (line.StartsWith("data:"))
        {
            line = line[5..].TrimStart();
        }

        return line;
    }

    internal async Task<string?> ReadLine(StreamReader reader, CancellationToken token)
    {
        if (capabilities.Streaming)
        {
            var readLineResult = await reader.ReadLineAsync(token);

            return readLineResult;
        }

        var remainingText = await reader.ReadToEndAsync(token);

        return remainingText;
    }

    internal static bool IsIgnoredLine(string line)
    {
        bool empty = string.IsNullOrWhiteSpace(line) || line.StartsWith(':');

        var isIgnoredLineResult = empty || line.StartsWith("event:");

        return isIgnoredLineResult;
    }

    internal IEnumerable<Delta> ParseChunk(JsonElement root, StringBuilder name, StringBuilder arguments, ToolCallParts parts)
    {
        JsonElement message = default;

        if (ollama)
        {
            root.TryGetProperty("message", out message);

            yield return new(InputTokens: Count(root, "prompt_eval_count"), OutputTokens: Count(root, "eval_count"));
        }
        else
        {
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                yield return new(InputTokens: Count(usage, "prompt_tokens"), OutputTokens: Count(usage, "completion_tokens"));
            }

            if (root.GetProperty("choices").GetArrayLength() > 0)
            {
                var property = capabilities.Streaming ? "delta" : "message";

                message = root.GetProperty("choices")[0].GetProperty(property);
            }
        }

        foreach (var delta in ParseMessage(message, name, arguments, parts))
        {
            yield return delta;
        }
    }

    IEnumerable<Delta> ParseMessage(JsonElement message, StringBuilder name, StringBuilder arguments, ToolCallParts parts)
    {
        if (message.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        if (message.TryGetProperty("content", out var content))
        {
            yield return new(content.ToString());
        }

        if (!message.TryGetProperty("tool_calls", out var calls) || calls.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        bool indexedOllama = ollama && calls.EnumerateArray().All(item =>
            item.TryGetProperty("function", out var function) && function.TryGetProperty("index", out _));

        if (!ollama || indexedOllama)
        {
            parts.Add(calls);

            yield break;
        }

        foreach (var item in calls.EnumerateArray())
        {
            // Ollama can emit additional complete calls in later chunks. Keep the first.
            if (ollama && name.Length > 0)
            {
                continue;
            }

            var function = item.GetProperty("function");

            if (function.TryGetProperty("name", out var keyName))
            {
                name.Append(keyName.ToString());
            }

            if (function.TryGetProperty("arguments", out var args))
            {
                arguments.Append(args.ToString());
            }

            if (arguments.Length > 128000)
            {
                throw new InvalidDataException("Oversized tool call.");
            }
        }
    }

    static int? Count(JsonElement item, string key)
    {
        if (item.TryGetProperty(key, out var value) && value.TryGetInt32(out int count))
        {
            return count;
        }

        return null;
    }
}
