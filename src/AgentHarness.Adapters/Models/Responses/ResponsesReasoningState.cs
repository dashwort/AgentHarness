using System.Text.Json;
using AgentHarness.Domain;

namespace AgentHarness.Adapters.Models.Responses;

internal sealed class ResponsesReasoningState
{
    private readonly List<JsonElement> _pending = [];

    private readonly Dictionary<string, (JsonElement Item, JsonElement[] Reasoning)> _calls = [];

    private readonly Dictionary<string, (JsonElement Item, JsonElement[] Reasoning)> _staged = [];

    internal void BeginResponse()
    {
        _pending.Clear();

        _staged.Clear();
    }

    internal void CompleteResponse()
    {
        foreach (var entry in _staged)
        {
            _calls[entry.Key] = entry.Value;
        }

        _staged.Clear();

        _pending.Clear();
    }

    internal void Observe(JsonElement root)
    {
        var item = root.GetProperty("item");

        string? type = item.GetProperty("type").GetString();

        if (type == "reasoning" && item.TryGetProperty("encrypted_content", out _))
        {
            _pending.Add(item.Clone());

            return;
        }

        if (type == "function_call" && item.TryGetProperty("call_id", out _))
        {
            RecordCall(item);
        }
    }

    internal void Append(List<object> messages, Call call, string fallbackId, string output)
    {
        string? providerId = call.ProviderCallId;

        if (providerId != null && _calls.TryGetValue(providerId, out var saved))
        {
            foreach (var reasoning in saved.Reasoning)
            {
                messages.Add(reasoning);
            }

            messages.Add(saved.Item);

            string id = saved.Item.GetProperty("call_id").GetString() ?? fallbackId;

            messages.Add(new
            {
                type = "function_call_output",
                call_id = id,
                output
            });

            return;
        }

        string fallback = providerId ?? fallbackId;

        messages.Add(new
        {
            type = "function_call",
            call_id = fallback,
            name = call.Name,
            arguments = call.Arguments
        });

        messages.Add(new
        {
            type = "function_call_output",
            call_id = fallback,
            output
        });
    }

    private void RecordCall(JsonElement item)
    {
        string id = item.GetProperty("call_id").GetString() ?? "";

        _staged[id] = (item.Clone(), [.. _pending]);

        _pending.Clear();
    }
}
