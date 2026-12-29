using System.Runtime.CompilerServices;
using System.Net.Http.Json;
using System.Text.Json;
using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Adapters.Models.Providers;

/// <summary>Streams Anthropic Messages events and structured tool requests.</summary>
public sealed class AnthropicModel(HttpClient http, Capabilities caps, Uri endpoint, string? key) : IModelProvider
{
    /// <summary>Gets the selected model limits.</summary>
    public Capabilities Capabilities => caps;

    /// <summary>Gets the endpoint-specific session identity.</summary>
    public string Identity => "anthropic:" + endpoint + ":" + caps.Model;

    /// <summary>Streams content and stops only on a complete provider message.</summary>
    public async IAsyncEnumerable<Delta> StreamAsync(ModelInput input, [EnumeratorCancellation] CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint, "messages"));

        ModelDiscovery.Authorize(request, "anthropic", key);

        request.Content = JsonContent.Create(Body(input));

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);

        response.EnsureSuccessStatusCode();

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));

        var block = new AnthropicBlock();

        while (await reader.ReadLineAsync(token) is string line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            using var json = JsonDocument.Parse(line[5..]);

            var root = json.RootElement;

            if (root.GetProperty("type").GetString() == "message_stop")
            {
                yield break;
            }

            var delta = block.Read(root);

            if (delta != null)
            {
                yield return delta;
            }
        }

        throw new EndOfStreamException("Incomplete provider stream.");
    }

    private object Body(ModelInput input)
    {
        var tools = input.Tools.Select(tool => new
        {
            name = tool.Name,
            description = tool.Description,
            input_schema = JsonSerializer.Deserialize<JsonElement>(tool.Schema)
        });

        var data = new
        {
            model = caps.Model,
            system = string.Join("\n", input.Messages.Where(m => m.Role == "system").Select(m => m.Text)),
            messages = Turns(input),
            max_tokens = input.MaxOutput,
            tools,
            stream = true
        };

        return data;
    }

    private static List<object> Turns(ModelInput input)
    {
        var turns = new List<object>();

        for (int i = 0; i < input.Messages.Length; i++)
        {
            var message = input.Messages[i];

            if (message.Role == "system")
            {
                continue;
            }

            bool position = input.ToolCallIndices.IsDefault || input.ToolCallIndices.Contains(i);

            bool pair = message.Role == "assistant" && i + 1 < input.Messages.Length;

            if (position && pair)
            {
                var call = HttpModel.ParseToolPair(message, input.Messages[i + 1]);

                if (call != null)
                {
                    AddPair(turns, call, input.Messages[++i].Text, i);

                    continue;
                }
            }

            turns.Add(new
            {
                role = message.Role,
                content = message.Text
            });
        }

        return turns;
    }

    private static void AddPair(List<object> turns, Call call, string text, int index)
    {
        var id = "toolu_" + index;

        var invocation = new
        {
            type = "tool_use",
            id,
            name = call.Name,
            input = JsonSerializer.Deserialize<JsonElement>(call.Arguments)
        };

        var result = new
        {
            type = "tool_result",
            tool_use_id = id,
            content = text
        };

        turns.Add(new
        {
            role = "assistant",
            content = new[] { invocation }
        });

        turns.Add(new
        {
            role = "user",
            content = new[] { result }
        });
    }
}
