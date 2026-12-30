using AgentHarness.Protocol;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text;
using AgentHarness.Adapters.Models.Responses;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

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
        if (input.SingleAttempt)
        {
            await foreach (var delta in SingleRequest(input, token))
            {
                yield return delta;
            }

            yield break;
        }

        await foreach (var delta in StandaloneRequest(input, token))
        {
            yield return delta;
        }
    }

    private async IAsyncEnumerable<Delta> StandaloneRequest(ModelInput input, [EnumeratorCancellation] CancellationToken token)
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
                answered |= HasResult(delta);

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
                yield return new(InputTokens: totalInput, OutputTokens: totalOutput)
                {
                    TextTools = true
                };
            }

            break;
        }
    }

    private async IAsyncEnumerable<Delta> SingleRequest(ModelInput input, [EnumeratorCancellation] CancellationToken token)
    {
        bool answered = false;

        int generated = 0;

        await foreach (var delta in StreamResponse(input, input.TextTools, token))
        {
            answered |= HasResult(delta);

            generated = delta.OutputTokens ?? generated;

            yield return delta;
        }

        bool native = ollama && capabilities.Structured && !input.TextTools;

        bool canFallback = !answered && input.Tools.Length > 0 && generated < input.MaxOutput;

        if (native && canFallback)
        {
            yield return new Delta { Finish = ModelFinish.TextFallback };
        }
    }

    private static bool HasResult(Delta delta)
    {
        bool stopped = delta.Finish is ModelFinish.Length or ModelFinish.Refusal or ModelFinish.Interrupted;

        bool result = stopped || !string.IsNullOrWhiteSpace(delta.Text) || delta.Call != null;

        return result;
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
        var body = new ChatRequest(capabilities, ollama, think, effort).BuildBody(input, textTools);

        var decoder = new ChatResponse(capabilities, ollama);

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
            var line = await decoder.ReadLine(reader, token);

            if (line == null)
            {
                break;
            }

            line = decoder.NormalizeLine(line);

            done = line == "[DONE]";

            if (done)
            {
                break;
            }

            if (ChatResponse.IsIgnoredLine(line))
            {
                continue;
            }

            using var document = JsonDocument.Parse(line);

            var root = document.RootElement;

            CheckRoot(root);

            done = await ReportThinkingAsync(root, token);

            foreach (var delta in decoder.ParseChunk(root, name, arguments, parts))
            {
                yield return delta;
            }

            done |= !capabilities.Streaming;
        }

        EnsureComplete(done);

        foreach (var delta in Completion(decoder, parts, name, arguments))
        {
            yield return delta;
        }
    }

    private IEnumerable<Delta> Completion(ChatResponse decoder, ToolCallParts parts, StringBuilder name, StringBuilder arguments)
    {
        if (decoder.Finish is ModelFinish.Length or ModelFinish.Refusal or ModelFinish.Interrupted)
        {
            yield return new Delta { Finish = decoder.Finish };

            yield break;
        }

        bool requested = false;

        foreach (var delta in FinishCalls(parts, name, arguments))
        {
            if (!ollama && decoder.Finish != ModelFinish.ToolCalls)
            {
                yield return new Delta { Finish = ModelFinish.Interrupted };

                yield break;
            }

            requested = true;

            yield return delta;
        }

        var finish = decoder.Finish ?? ModelFinish.Stop;

        yield return new Delta { Finish = requested ? ModelFinish.ToolCalls : finish };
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
}
