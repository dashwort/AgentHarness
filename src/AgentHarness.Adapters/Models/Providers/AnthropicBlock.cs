using System.Text;
using System.Text.Json;
using AgentHarness.Core.Domain;

namespace AgentHarness.Adapters.Models.Providers;

internal sealed class AnthropicBlock
{
    private readonly StringBuilder _arguments = new();

    private string? _tool;

    internal Delta? Read(JsonElement item)
    {
        Delta? result = item.GetProperty("type").GetString() switch
        {
            "content_block_start" => Start(item.GetProperty("content_block")),
            "content_block_delta" => Append(item.GetProperty("delta")),
            "content_block_stop" => Finish(),
            "message_start" => new(InputTokens: item.GetProperty("message").GetProperty("usage").GetProperty("input_tokens").GetInt32()),
            "message_delta" => new(OutputTokens: item.GetProperty("usage").GetProperty("output_tokens").GetInt32()),
            "error" => throw new InvalidDataException("Anthropic reported a streaming error."),
            _ => null
        };

        return result;
    }

    private Delta? Start(JsonElement block)
    {
        if (block.GetProperty("type").GetString() == "tool_use")
        {
            _tool = block.GetProperty("name").GetString();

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

        var result = new Delta(Call: new(_tool, args));

        _tool = null;

        return result;
    }
}
