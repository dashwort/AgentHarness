using AgentHarness.Tests.Runtime;
using AgentHarness.Application;
using AgentHarness.Protocol;
using AgentHarness.Adapters.Models;
using AgentHarness.Domain;
using System.Text.Json;
using Xunit;

namespace AgentHarness.Tests.Models;

public class ModelTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task StructuredAnswersOnlyDispatchTextInExplicitFallbackMode(bool fallback, int expected)
    {
        const string empty = """{"message":{"role":"assistant","content":""},"done":true}""";

        const string example = """{"message":{"role":"assistant","content":"{\"name\":\"count\",\"arguments\":{}}"},"done":true}""";

        const string done = """{"message":{"role":"assistant","content":"done"},"done":true}""";

        using var handler = new SequenceHandler(fallback ? empty : example, fallback ? example : done, done);

        using var client = new HttpClient(handler);

        var model = new HttpModel(client, new("test"), new Uri("http://localhost:11434"), true);

        var tools = new RunnerCounter();

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

        var state = await runner.RunAsync(new("example", "Show me an example JSON call"));

        Assert.Equal(expected, tools.Count);

        Assert.Equal(fallback ? "done" : """{"name":"count","arguments":{}}""", state.Answer);
    }

    [Fact]
    public async Task RetriesEmptyOllamaToolResponseWithTextTools()
    {
        const string empty = """{"message":{"role":"assistant","content":""},"done":true,"prompt_eval_count":10,"eval_count":5}""";

        const string answer = """{"message":{"role":"assistant","content":"{\"name\":\"write_file\",\"arguments\":{\"path\":\"a\"}}"},"done":true,"prompt_eval_count":12,"eval_count":7}""";

        using var handler = new SequenceHandler(empty, answer);

        using var client = new HttpClient(handler);

        var model = new HttpModel(client, new("qwen3:8b"), new Uri("http://localhost:11434"), true);

        var deltas = new List<Delta>();

        var previousCall = Wire.Encode(new Call(BuiltinToolNames.ReadFile, """{"path":"a"}"""));

        await foreach (var delta in model.StreamAsync(new([new("system", "Solve"), new("user", "Create a file"),
            new("assistant", previousCall), new("user", "read_file ok: content")],
            [new(BuiltinToolNames.WriteFile, "Write")], 500), default))
        {
            deltas.Add(delta);
        }

        Assert.Equal(2, handler.Requests.Count);

        using var fallback = JsonDocument.Parse(handler.Requests[1]);

        Assert.False(fallback.RootElement.TryGetProperty("tools", out _));

        Assert.Equal(495, fallback.RootElement.GetProperty("options").GetProperty("num_predict").GetInt32());

        Assert.DoesNotContain(fallback.RootElement.GetProperty("messages").EnumerateArray(),
            message => message.GetProperty("role").GetString() == "tool" || message.TryGetProperty("tool_calls", out _));

        var catalog = fallback.RootElement.GetProperty("messages")[1];

        Assert.Equal("user", catalog.GetProperty("role").GetString());

        Assert.Contains("write_file", catalog.GetProperty("content").GetString());

        Assert.Contains(deltas, delta => Wire.ParseCall(delta.Text)?.Name == BuiltinToolNames.WriteFile);

        Assert.Contains(deltas, delta => delta.InputTokens == 22 && delta.OutputTokens == 12);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DecodesStructuredStreams(bool ollama)
    {
        using var client = new HttpClient(new ModelHandler(ollama));

        var model = new HttpModel(client, new("sample"), new Uri("http://localhost:11434/"), ollama);

        var deltas = new List<Delta>();

        await foreach (var delta in model.StreamAsync(new([new("user", "test"), new("assistant", Wire.Encode(new Call(BuiltinToolNames.ReadFile, """{"path":"a"}"""))),
            new("user", "read_file ok: result")], [new(BuiltinToolNames.ReadFile, "read")], 500)
        {
            ToolCallIndices = [1]
        }, default))
        {
            deltas.Add(delta);
        }

        Assert.Contains(deltas, d => d.Call?.Name == BuiltinToolNames.ReadFile && d.Call.Get("path") == "a");

        Assert.Contains(deltas, d => d.OutputTokens == 2);
    }
}
