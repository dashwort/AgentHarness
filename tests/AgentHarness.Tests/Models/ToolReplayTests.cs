using AgentHarness.Adapters.Models;
using AgentHarness.Adapters.Models.Providers;
using AgentHarness.Composition;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using System.Text.Json;
using Xunit;

namespace AgentHarness.Tests.Models;

public sealed class ToolReplayTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    [Theory]
    [InlineData("ollama", true)]
    [InlineData("ollama", false)]
    [InlineData("chat", true)]
    [InlineData("chat", false)]
    [InlineData("responses", true)]
    [InlineData("responses", false)]
    [InlineData("anthropic", true)]
    [InlineData("anthropic", false)]
    public async Task RunnerReplaysOnlyRecordedPairsBeforeAndAfterRestart(string kind, bool present)
    {
        var workspace = _root.CreateSubdirectory("workspace").FullName;

        if (present)
        {
            await File.WriteAllTextAsync(Path.Combine(workspace, "a"), "green");
        }

        var home = Path.Combine(_root.FullName, "state");

        var factory = new RuntimeFactory(new(workspace, home, new(), new(), []));

        using var handler = new SequenceHandler(Read(kind), Stop(kind), Done(kind));

        using var http = new HttpClient(handler);

        var request = new Request("test", "read file a")
        {
            Conversation = [new("user", "Example"), new("assistant", """{"name":"read_file","arguments":{}}"""),
                new("user", "read_file ok: example"), new("assistant", "ignored")]
        };

        await using (var runtime = await factory.ComposeAsync(request.Id, Provider(kind, http), default))
        {
            var state = await runtime.Runner.RunAsync(request);

            Assert.Equal(Reason.OutputLimit, state.Stop);

            Assert.Equal(present ? ToolResultCode.Success : ToolResultCode.Failure, Assert.Single(state.Evidence).Result);
        }

        AssertPair(kind, handler.Requests[1], present);

        await using var resumed = await factory.ComposeAsync(request.Id, Provider(kind, http), default);

        var result = await resumed.Runner.ResumeAsync(request.Id);

        Assert.Equal(Reason.Completed, result.Stop);

        Assert.Single(result.Evidence);

        AssertPair(kind, handler.Requests[2], present);
    }

    private static IModelProvider Provider(string kind, HttpClient http)
    {
        var uri = new Uri("http://localhost/");

        IModelProvider provider = kind switch
        {
            "responses" => new OpenAiResponsesModel(http, new("mock"), uri),
            "anthropic" => new AnthropicModel(http, new("mock"), uri, "test"),
            _ => new HttpModel(http, new("mock"), uri, kind == "ollama")
        };

        return provider;
    }

    private static string Read(string kind)
    {
        var response = kind switch
        {
            "ollama" => """{"message":{"tool_calls":[{"function":{"name":"read_file","arguments":{"path":"a"}}}]},"done":true}""",
            "chat" => """
                data: {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"id-1","function":{"name":"read_file","arguments":"{\"path\":\"a\"}"}}]},"finish_reason":"tool_calls"}]}
                data: [DONE]
                """,
            "responses" => """
                data: {"type":"response.output_item.done","item":{"type":"function_call","call_id":"id-1","name":"read_file","arguments":"{\"path\":\"a\"}"}}
                data: {"type":"response.completed","response":{}}
                """,
            _ => """
                data: {"type":"content_block_start","content_block":{"type":"tool_use","name":"read_file","id":"id-1"}}
                data: {"type":"content_block_delta","delta":{"partial_json":"{\"path\":\"a\"}"}}
                data: {"type":"content_block_stop"}
                data: {"type":"message_delta","delta":{"stop_reason":"tool_use"}}
                data: {"type":"message_stop"}
                """
        };

        return response;
    }

    private static string Stop(string kind)
    {
        var response = kind switch
        {
            "ollama" => """{"message":{"content":"cut"},"done_reason":"length","done":true}""",
            "chat" => """
                data: {"choices":[{"delta":{"content":"cut"},"finish_reason":"length"}]}
                data: [DONE]
                """,
            "responses" => """data: {"type":"response.incomplete","response":{"incomplete_details":{"reason":"max_output_tokens"}}}""",
            _ => """
                data: {"type":"message_delta","delta":{"stop_reason":"max_tokens"}}
                data: {"type":"message_stop"}
                """
        };

        return response;
    }

    private static string Done(string kind)
    {
        var response = kind switch
        {
            "ollama" => """{"message":{"content":"done"},"done":true}""",
            "chat" => """
                data: {"choices":[{"delta":{"content":"done"},"finish_reason":"stop"}]}
                data: [DONE]
                """,
            "responses" => """
                data: {"type":"response.output_text.delta","delta":"done"}
                data: {"type":"response.completed","response":{}}
                """,
            _ => """
                data: {"type":"content_block_delta","delta":{"text":"done"}}
                data: {"type":"message_stop"}
                """
        };

        return response;
    }

    private static void AssertPair(string kind, string body, bool present)
    {
        using var json = JsonDocument.Parse(body);

        var messages = json.RootElement.GetProperty(kind == "responses" ? "input" : "messages").EnumerateArray().ToArray();

        if (kind == "responses")
        {
            var result = Assert.Single(messages, m => Has(m, "type", "function_call_output"));

            Assert.Equal("id-1", result.GetProperty("call_id").GetString());

            Assert.Contains(present ? "green" : "failed", result.GetProperty("output").GetString());

            return;
        }

        if (kind == "anthropic")
        {
            var blocks = messages.Select(m => m.GetProperty("content")).Where(content => content.ValueKind == JsonValueKind.Array);

            var result = Assert.Single(blocks, content => Has(content[0], "type", "tool_result"))[0];

            Assert.Equal("id-1", result.GetProperty("tool_use_id").GetString());

            Assert.Equal(!present, result.GetProperty("is_error").GetBoolean());

            Assert.Contains(present ? "green" : "failed", result.GetProperty("content").GetString());

            return;
        }

        var tool = Assert.Single(messages, m => Has(m, "role", "tool"));

        var call = Assert.Single(messages, m => m.TryGetProperty("tool_calls", out _)).GetProperty("tool_calls")[0];

        Assert.Equal("read_file", call.GetProperty("function").GetProperty("name").GetString());

        Assert.Contains(present ? "green" : "failed", tool.GetProperty("content").GetString());

        if (kind == "chat")
        {
            Assert.Equal("id-1", tool.GetProperty("tool_call_id").GetString());

            Assert.Equal("id-1", call.GetProperty("id").GetString());
        }
    }

    private static bool Has(JsonElement element, string name, string value)
    {
        bool matches = element.TryGetProperty(name, out var field) && field.GetString() == value;

        return matches;
    }

    public void Dispose() => _root.Delete(true);
}
