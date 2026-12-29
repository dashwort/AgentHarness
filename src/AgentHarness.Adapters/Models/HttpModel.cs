using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text;
using AgentHarness.Adapters.Models.Responses;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Adapters.Models;

/// <summary>Connects the runner to an Ollama or OpenAI-compatible chat endpoint.</summary>
public sealed class HttpModel(HttpClient client, Capabilities capabilities, Uri endpoint, bool ollama,
    string? key = null, bool think = false, string? effort = null) : IModelProvider
{
    /// <summary>Receives the optional Ollama display stream outside the answer and tool protocol.</summary>
    public Func<string, CancellationToken, ValueTask>? OnThinking
    {
        get; init;
    }

    /// <summary>Gets the provider capabilities.</summary>
    public Capabilities Capabilities => capabilities;

    /// <summary>Gets a stable identity for the endpoint and model configuration.</summary>
    public string Identity
    {
        get
        {
            var config = Wire.Encode(new
            {
                ollama,
                endpoint = endpoint.AbsoluteUri.TrimEnd('/'),
                capabilities,
                think,
                effort
            });

            var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(config));

            var identity = Convert.ToHexString(hash);

            return identity;
        }
    }

    /// <summary>Streams model output and tool calls for the supplied conversation.</summary>

    public async IAsyncEnumerable<Delta> StreamAsync(ModelInput input, [EnumeratorCancellation] CancellationToken token)
    {
        bool textTools = false;

        int? totalInput = null;

        int? totalOutput = null;

        bool canFallback = ollama && capabilities.Structured && input.Tools.Length > 0;

        while (true)
        {
            bool answered = false;

            int? prompt = null;

            int? generated = null;

            await foreach (var delta in StreamResponse(input, textTools, token))
            {
                answered |= !string.IsNullOrWhiteSpace(delta.Text) || delta.Call != null;

                prompt = delta.InputTokens ?? prompt;

                generated = delta.OutputTokens ?? generated;

                yield return delta;
            }

            totalInput = AddCounts(totalInput, prompt);

            totalOutput = AddCounts(totalOutput, generated);

            if (!answered && !textTools && canFallback)
            {
                if (generated >= input.MaxOutput)
                {
                    break;
                }

                // Some Ollama models return an empty completed response with native tools.
                textTools = true;

                input = input with
                {
                    MaxOutput = input.MaxOutput - (generated ?? 0)
                };

                continue;
            }

            if (textTools)
            {
                yield return new(InputTokens: totalInput, OutputTokens: totalOutput);
            }

            break;
        }
    }

    private static int? AddCounts(int? first, int? second)
    {
        if (first == null && second == null)
        {
            return null;
        }

        int count = (first ?? 0) + (second ?? 0);

        return count;
    }

    private async IAsyncEnumerable<Delta> StreamResponse(ModelInput input, bool textTools,
        [EnumeratorCancellation] CancellationToken token)
    {
        var body = BuildBody(input, textTools);

        using var request = CreateRequest(body);

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);

        CheckResponse(response);

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));

        var arguments = new StringBuilder();

        var name = new StringBuilder();

        var parts = new ToolCallParts();

        bool done = false;

        while (!done)
        {
            var line = await ReadLine(reader, token);

            if (line == null)
            {
                break;
            }

            line = NormalizeLine(line);

            done = line == "[DONE]";

            if (done)
            {
                break;
            }

            if (IsIgnoredLine(line))
            {
                continue;
            }

            using var document = JsonDocument.Parse(line);

            var root = document.RootElement;

            CheckRoot(root);

            done = await ReportThinkingAsync(root, token);

            foreach (var delta in ParseChunk(root, name, arguments, parts))
            {
                yield return delta;
            }

            done |= !capabilities.Streaming;
        }

        EnsureComplete(done);

        foreach (var delta in FinishCalls(parts, name, arguments))
        {
            yield return delta;
        }
    }

    private async ValueTask<bool> ReportThinkingAsync(JsonElement root, CancellationToken token)
    {
        if (!ollama)
        {
            return false;
        }

        bool done = root.TryGetProperty("done", out var finished) && finished.GetBoolean();

        if (!think && effort == null)
        {
            return done;
        }

        if (OnThinking == null || !root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object)
        {
            return done;
        }

        if (message.TryGetProperty("thinking", out var value) && value.ValueKind == JsonValueKind.String)
        {
            string? part = value.GetString();

            if (!string.IsNullOrEmpty(part))
            {
                await OnThinking(part, token);
            }
        }

        return done;
    }

    private static void CheckRoot(JsonElement root)
    {
        if (root.TryGetProperty("error", out _))
        {
            throw new InvalidDataException("Provider reported an error.");
        }
    }

    private static IEnumerable<Delta> FinishCalls(ToolCallParts parts, StringBuilder name, StringBuilder arguments)
    {
        foreach (var call in parts.Calls())
        {
            yield return new(Call: call);
        }

        if (name.Length > 0)
        {
            yield return new(Call: new(name.ToString(), arguments.ToString()));
        }
    }

    Dictionary<string, object> BuildBody(ModelInput input, bool textTools)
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
                    "\nFor a tool call reply with only {\"name\":\"tool_name\",\"arguments\":{}}.\nAvailable tools: " + Wire.Encode(tools)
            };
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

            bool toolPosition = input.ToolCallIndices.IsDefault || input.ToolCallIndices.Contains(i);

            bool structuredCall = capabilities.Structured && !textTools && toolPosition;

            if (structuredCall && message.Role == "assistant" && i + 1 < input.Messages.Length)
            {
                var call = ParseToolPair(message, input.Messages[i + 1]);

                if (call != null)
                {
                    AddToolMessages(messages, call, "call_" + i, input.Messages[++i].Text);

                    continue;
                }
            }

            messages.Add(new
            {
                role = message.Role,
                content = message.Text
            });
        }

        return messages;
    }

    internal static Call? ParseToolPair(Message message, Message result)
    {
        if (result.Role != "user" || !message.Text.TrimStart().StartsWith('{'))
        {
            return null;
        }

        try
        {
            var call = JsonSerializer.Deserialize<Call>(message.Text, Wire.Json);

            if (call == null || string.IsNullOrEmpty(call.Name) || !call.Valid())
            {
                return null;
            }

            bool successful = result.Text.StartsWith(call.Name + " ok: ", StringComparison.Ordinal);

            bool failed = result.Text.StartsWith(call.Name + " failed: ", StringComparison.Ordinal);

            if (successful || failed)
            {
                return call;
            }
        }
        catch (JsonException)
        {
            // Ordinary assistant text can begin with a JSON fragment.
        }

        return null;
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

    HttpRequestMessage CreateRequest(Dictionary<string, object> body)
    {
        var suffix = ollama ? "/api/chat" : "/chat/completions";

        var uri = endpoint.AbsoluteUri.TrimEnd('/') + suffix;

        var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(Wire.Encode(body), Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrEmpty(key))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        return request;
    }

    static void CheckResponse(HttpResponseMessage response)
    {
        int status = (int)response.StatusCode;

        bool clientError = status >= 400 && status < 500;

        if (status is 408 or 429)
        {
            clientError = false;
        }

        if (!response.IsSuccessStatusCode && clientError)
        {
            throw new InvalidDataException($"Provider returned HTTP {(int)response.StatusCode}.");
        }

        response.EnsureSuccessStatusCode();
    }

    static void EnsureComplete(bool done)
    {
        if (!done)
        {
            throw new EndOfStreamException("Truncated provider response.");
        }
    }

    string NormalizeLine(string line)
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

    async Task<string?> ReadLine(StreamReader reader, CancellationToken token)
    {
        if (capabilities.Streaming)
        {
            var readLineResult = await reader.ReadLineAsync(token);

            return readLineResult;
        }

        var remainingText = await reader.ReadToEndAsync(token);

        return remainingText;
    }

    static bool IsIgnoredLine(string line)
    {
        bool empty = string.IsNullOrWhiteSpace(line) || line.StartsWith(':');

        var isIgnoredLineResult = empty || line.StartsWith("event:");

        return isIgnoredLineResult;
    }

    IEnumerable<Delta> ParseChunk(JsonElement root, StringBuilder name, StringBuilder arguments, ToolCallParts parts)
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
