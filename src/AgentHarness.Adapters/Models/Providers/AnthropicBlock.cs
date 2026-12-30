using System.Text;
using System.Text.Json;
using AgentHarness.Domain;

namespace AgentHarness.Adapters.Models.Providers;

internal sealed class AnthropicBlock
{
    private readonly StringBuilder _arguments = new();

    private string? _tool;
    private string? _id;

    internal Delta? Read(JsonElement item)
    {
        Delta? result = item.GetProperty("type").GetString() switch
        {
            "content_block_start" => Start(item.GetProperty("content_block")),
            "content_block_delta" => Append(item.GetProperty("delta")),
            "content_block_stop" => Finish(),
            "message_start" => new(InputTokens: item.GetProperty("message").GetProperty("usage").GetProperty("input_tokens").GetInt32()),
            "message_delta" => Completion(item),
            "error" => throw new InvalidDataException("Anthropic reported a streaming error."),
            _ => null
        };

        return result;
    }

    private static Delta Completion(JsonElement item)
    {
        string? reason = null;

        if (item.TryGetProperty("delta", out var delta) && delta.TryGetProperty("stop_reason", out var stop))
        {
            reason = stop.GetString();
        }

        int? generated = null;

        if (item.TryGetProperty("usage", out var usage) && usage.TryGetProperty("output_tokens", out var output))
        {
            generated = output.GetInt32();
        }

        var result = new Delta(OutputTokens: generated)
        {
            Finish = reason switch
            {
                "max_tokens" or "model_context_window_exceeded" => ModelFinish.Length,
                "refusal" => ModelFinish.Refusal,
                "end_turn" or "stop_sequence" => ModelFinish.Stop,
                "tool_use" => ModelFinish.ToolCalls,
                null => null,
                _ => ModelFinish.Interrupted
            }
        };

        return result;
    }

    private Delta? Start(JsonElement block)
    {
        if (block.GetProperty("type").GetString() == "tool_use")
        {
            _tool = block.GetProperty("name").GetString();

            _id = null;

            if (block.TryGetProperty("id", out var id))
            {
                _id = id.GetString();
            }

            _arguments.Clear();
        }

        return null;
    }

    private Delta? Append(JsonElement delta)
    {
        if (delta.TryGetProperty("partial_json", out var part))
        {
            _arguments.Append(part.GetString());
        }

        if (delta.TryGetProperty("text", out var text))
        {
            var fragment = new Delta(text.GetString()!);

            return fragment;
        }

        return null;
    }

    private Delta? Finish()
    {
        if (_tool == null)
        {
            return null;
        }

        string args = _arguments.ToString();

        if (args.Length == 0)
        {
            args = "{}";
        }

        var call = new Call(_tool, args) { ProviderCallId = _id };

        var result = new Delta(Call: call);

        _tool = null;

        return result;
    }
}
