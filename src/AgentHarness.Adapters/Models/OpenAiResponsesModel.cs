using AgentHarness.Protocol;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using AgentHarness.Adapters.Models.Responses;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Adapters.Models;

/// <summary>Streams documented OpenAI Responses API events and optional reasoning summaries.</summary>
public sealed class OpenAiResponsesModel(HttpClient client, Capabilities capabilities, Uri endpoint,
    string? key = null, bool reasoning = false, string? effort = null) : IModelProvider
{
    private readonly ResponsesReasoningState _history = new();

    /// <summary>Gets the model capabilities.</summary>
    public Capabilities Capabilities => capabilities;

    /// <summary>Gets the configuration identity used by session recovery.</summary>
    public string Identity
    {
        get
        {
            var config = Wire.Encode(new
            {
                endpoint = endpoint.AbsoluteUri,
                capabilities,
                reasoning,
                effort
            });

            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(config));

            var identity = Convert.ToHexString(hash);

            return identity;
        }
    }

    /// <summary>Streams text, summary, tool calls and usage from the Responses API.</summary>
    public async IAsyncEnumerable<Delta> StreamAsync(ModelInput input, [EnumeratorCancellation] CancellationToken token)
    {
        _history.BeginResponse();

        try
        {
            await foreach (var delta in StreamResponse(input, token))
            {
                yield return delta;
            }
        }
        finally
        {
            _history.BeginResponse();
        }
    }

    private async IAsyncEnumerable<Delta> StreamResponse(ModelInput input, [EnumeratorCancellation] CancellationToken token)
    {

        using var request = CreateRequest(input);

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);

        CheckResponse(response);

        using var stream = await response.Content.ReadAsStreamAsync(token);

        using var reader = new StreamReader(stream);

        bool completed = false;

        while (await reader.ReadLineAsync(token) is string line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            using var document = JsonDocument.Parse(line[5..].Trim());

            var root = document.RootElement;

            string type = ResponsesEvent.Type(root);

            CheckFailure(type);

            if (type == "response.output_item.done")
            {
                _history.Observe(root);
            }

            var delta = ResponsesEvent.Read(root, type);

            if (delta != null)
            {
                yield return delta;
            }

            if (type == "response.incomplete")
            {
                yield break;
            }

            if (type == "response.completed")
            {
                token.ThrowIfCancellationRequested();

                _history.CompleteResponse();

                completed = true;

                break;
            }
        }

        if (!completed)
        {
            throw new IOException("The provider stream ended before completion.");
        }
    }

    private HttpRequestMessage CreateRequest(ModelInput input)
    {
        var uri = new Uri(endpoint.AbsoluteUri.TrimEnd('/') + "/responses");

        var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = JsonContent.Create(ResponsesRequest.Build(input, capabilities, reasoning, _history, effort))
        };

        if (!string.IsNullOrEmpty(key))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        return request;
    }

    private static void CheckFailure(string type)
    {
        if (type is "error" or "response.failed")
        {
            throw new IOException("The provider did not complete the response.");
        }
    }

    private static void CheckResponse(HttpResponseMessage response)
    {
        int status = (int)response.StatusCode;

        bool clientError = status >= 400 && status < 500;

        bool retryable = status is 408 or 429;

        if (clientError && !retryable)
        {
            throw new InvalidDataException($"Provider returned HTTP {status}.");
        }

        response.EnsureSuccessStatusCode();
    }
}
