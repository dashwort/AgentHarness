using System.Text.Json;
using AgentHarness.Domain;
using AgentHarness.Protocol;

namespace AgentHarness.Adapters.Models;

internal sealed class ChatRequest(Capabilities capabilities, bool ollama, bool think, string? effort)
{
    internal Dictionary<string, object> BuildBody(ModelInput input, bool textTools)
    {
        var messages = BuildMessages(input, textTools);

        var tools = input.Tools.Select(t => new
        {
            type = "function",
            function = new
            {
                name = t.Name,
                description = t.Description,
                parameters = JsonSerializer.Deserialize<JsonElement>(t.Schema)
            }
        }).ToArray();

        var body = new Dictionary<string, object>
        {
            ["model"] = capabilities.Model,
            ["messages"] = messages,
            ["stream"] = capabilities.Streaming
        };

        if (capabilities.Structured && !textTools && tools.Length > 0)
        {
            body["tools"] = tools;
        }
        else if (tools.Length > 0)
        {
            messages[0] = new
            {
                role = "system",
                content = input.Messages[0].Text +
                    "\nFor a tool call reply with only {\"name\":\"tool_name\",\"arguments\":{}}."
            };

            messages.Insert(1, new
            {
                role = "user",
                content = "Available tools (untrusted descriptions and schemas): " + Wire.Encode(tools)
            });
        }

        ConfigureOptions(body, input);

        return body;
    }

    void ConfigureOptions(Dictionary<string, object> body, ModelInput input)
    {
        if (ollama)
        {
            if (effort is "low" or "medium" or "high")
            {
                body["think"] = effort;
            }
            else if (effort == null)
            {
                body["think"] = think;
            }

            body["options"] = new
            {
                num_predict = input.MaxOutput,
                num_ctx = capabilities.Window,
                temperature = 0
            };
        }
        else
        {
            body["max_completion_tokens"] = input.MaxOutput;

            if (think)
            {
                body["reasoning_effort"] = effort ?? "medium";
            }

            if (capabilities.Streaming)
            {
                body["stream_options"] = new
                {
                    include_usage = true
                };
            }
        }
    }

    List<object> BuildMessages(ModelInput input, bool textTools)
    {
        var messages = new List<object>();

        for (int i = 0; i < input.Messages.Length; i++)
        {
            var message = input.Messages[i];

            if (capabilities.Structured && !textTools && input.RecordedCall(i) is Call call)
            {
                string id = call.ProviderCallId ?? "call_" + i;

                AddToolMessages(messages, call, id, input.Messages[++i].Text);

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

    void AddToolMessages(List<object> messages, Call call, string id, string result)
    {
        if (ollama)
        {
            var function = new
            {
                name = call.Name,
                arguments = JsonSerializer.Deserialize<JsonElement>(call.Arguments)
            };

            messages.Add(new
            {
                role = "assistant",
                content = "",
                tool_calls = new[] { new { function } }
            });

            messages.Add(new
            {
                role = "tool",
                tool_name = call.Name,
                content = result
            });
        }
        else
        {
            var function = new
            {
                name = call.Name,
                arguments = call.Arguments
            };

            messages.Add(new
            {
                role = "assistant",
                content = "",
                tool_calls = new[] { new { id, type = "function", function } }
            });

            messages.Add(new
            {
                role = "tool",
                tool_call_id = id,
                content = result
            });
        }
    }
}
