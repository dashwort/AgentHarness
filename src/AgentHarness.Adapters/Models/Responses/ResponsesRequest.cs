using System.Text.Json;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;

namespace AgentHarness.Adapters.Models.Responses;

internal static class ResponsesRequest
{
    internal static object Build(ModelInput input, Capabilities capabilities, bool reasoning, ResponsesReasoningState history, string? effort)
    {
        var body = new Dictionary<string, object>
        {
            ["model"] = capabilities.Model,
            ["input"] = Messages(input, history),
            ["max_output_tokens"] = input.MaxOutput,
            ["stream"] = true,
            ["store"] = false,
            ["include"] = new[] { "reasoning.encrypted_content" }
        };

        if (input.Tools.Length > 0)
        {
            body["tools"] = input.Tools.Select(ToolDefinition).ToArray();
        }

        if (reasoning)
        {
            body["reasoning"] = new
            {
                effort = effort ?? "medium",
                summary = "auto"
            };
        }
        else if (effort == "none")
        {
            body["reasoning"] = new
            {
                effort
            };
        }

        return body;
    }

    private static object ToolDefinition(Tool tool)
    {
        var definition = new
        {
            type = "function",
            name = tool.Name,
            description = tool.Description,
            parameters = JsonSerializer.Deserialize<JsonElement>(tool.Schema),
            strict = false
        };

        return definition;
    }

    private static List<object> Messages(ModelInput input, ResponsesReasoningState history)
    {
        var messages = new List<object>();

        for (int index = 0; index < input.Messages.Length; index++)
        {
            var message = input.Messages[index];

            var call = ToolCall(input, index);

            if (call != null && index + 1 < input.Messages.Length)
            {
                history.Append(messages, call, message.ProviderCallId, "call_" + index, input.Messages[++index].Text);

                continue;
            }

            messages.Add(new
            {
                role = message.Role,
                content = message.Text
            });
        }

        return messages;
    }

    private static Call? ToolCall(ModelInput input, int index)
    {
        bool marked = input.ToolCallIndices.IsDefault || input.ToolCallIndices.Contains(index);

        if (!marked || input.Messages[index].Role != "assistant")
        {
            return null;
        }

        try
        {
            var call = JsonSerializer.Deserialize<Call>(input.Messages[index].Text, Wire.Json);

            if (string.IsNullOrWhiteSpace(call?.Name))
            {
                return null;
            }

            return call;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
