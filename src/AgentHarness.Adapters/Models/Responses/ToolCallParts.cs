using AgentHarness.Protocol;
using System.Text.Json;
using System.Text;
using AgentHarness.Domain;

namespace AgentHarness.Adapters.Models.Responses;

internal sealed class ToolCallParts
{
    private readonly SortedDictionary<int, (StringBuilder Name, StringBuilder Arguments, string? Id)> _parts = [];

    internal void Add(JsonElement calls)
    {
        int position = 0;

        foreach (var item in calls.EnumerateArray())
        {
            var function = item.GetProperty("function");

            int index = Index(item, Index(function, position++));

            if (index < 0 || index >= 16)
            {
                throw new InvalidDataException("Too many tool calls.");
            }

            if (!_parts.TryGetValue(index, out var part))
            {
                part = (new(), new(), null);
            }

            if (item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
            {
                part.Id = id.GetString();
            }

            _parts[index] = part;

            if (function.TryGetProperty("name", out var name))
            {
                part.Name.Append(name.ToString());
            }

            if (function.TryGetProperty("arguments", out var arguments))
            {
                part.Arguments.Append(arguments.ToString());
            }

            if (part.Arguments.Length > 128000 || part.Name.Length > 256)
            {
                throw new InvalidDataException("Oversized tool call.");
            }
        }
    }

    private static int Index(JsonElement item, int fallback)
    {
        if (item.TryGetProperty("index", out var index) && index.TryGetInt32(out int value))
        {
            return value;
        }

        return fallback;
    }

    internal IEnumerable<Call> Calls()
    {
        foreach (var part in _parts.Values)
        {
            var call = new Call(part.Name.ToString(), part.Arguments.ToString()) { ProviderCallId = part.Id };

            if (string.IsNullOrEmpty(call.Name) || !call.Valid())
            {
                throw new InvalidDataException("Invalid tool call.");
            }

            yield return call;
        }
    }
}
