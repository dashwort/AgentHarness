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

    private const string Empty = """{"message":{"role":"assistant","content":""},"done":true,"prompt_eval_count":10,"eval_count":5}""";

    private const string Answer = """{"message":{"content":"done"},"done":true,"prompt_eval_count":12,"eval_count":7}""";

    [Fact]
    public async Task EmptyOllamaResponseSignalsFallbackWithoutAnotherRequest()
    {
        using var handler = new SequenceHandler(Empty, Answer);

        using var client = new HttpClient(handler);

        var model = new HttpModel(client, new("fixture"), new Uri("http://localhost"), true);

        var input = new ModelInput([new("system", "Solve"), new("user", "Create")], [new("count", "Count")], 500);

        var deltas = new List<Delta>();

        await foreach (var delta in model.StreamAsync(input, default))
        {
            deltas.Add(delta);
        }

        Assert.Single(handler.Requests);

        Assert.Single(deltas, d => d.Finish == ModelFinish.TextFallback);

        Assert.Contains(deltas, d => d.InputTokens == 10 && d.OutputTokens == 5);
    }

    [Fact]
    public async Task RunnerAdmitsReducedTextFallbackWithoutReplayingNativePairs()
    {
        const string first = """{"message":{"tool_calls":[{"function":{"name":"count","arguments":{}}}]},"done":true,"prompt_eval_count":20,"eval_count":3}""";

        using var handler = new SequenceHandler(first, Empty, Answer);

        using var client = new HttpClient(handler);

        var model = new HttpModel(client, new("fixture"), new Uri("http://localhost"), true);

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, new RunnerCounter(), new RunnerStore(), protocol, new ContextManager(protocol));

        var state = await runner.RunAsync(new("fallback", "Count", new(Output: 500)));

        Assert.Equal(3, handler.Requests.Count);

        Assert.Equal(3, state.Metrics.ModelCalls);

        Assert.Equal(42, state.Metrics.InputTokens);

        Assert.Equal(15, state.Metrics.OutputTokens);

        Assert.Equal("done", state.Answer);

        using var fallback = JsonDocument.Parse(handler.Requests[2]);

        Assert.False(fallback.RootElement.TryGetProperty("tools", out _));

        Assert.Equal(495, fallback.RootElement.GetProperty("options").GetProperty("num_predict").GetInt32());

        Assert.DoesNotContain(fallback.RootElement.GetProperty("messages").EnumerateArray(),
            message => message.GetProperty("role").GetString() == "tool" || message.TryGetProperty("tool_calls", out _));

        var catalog = fallback.RootElement.GetProperty("messages")[1];

        Assert.Equal("user", catalog.GetProperty("role").GetString());

        Assert.Contains("count", catalog.GetProperty("content").GetString());
    }

    [Fact]
    public async Task EmptyFallbackDoesNotRequestAnotherFallback()
    {
        using var handler = new SequenceHandler(Empty, Empty, Answer);

        using var client = new HttpClient(handler);

        var model = new HttpModel(client, new("fixture"), new Uri("http://localhost"), true);

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, new RunnerCounter(), new RunnerStore(), protocol, new ContextManager(protocol));

        var result = await runner.RunAsync(new("empty", "Test", new(Retries: 0)));

        Assert.Equal(Reason.ModelError, result.Stop);

        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DecodesStructuredStreams(bool ollama)
    {
        using var client = new HttpClient(new ModelHandler(ollama));

        var model = new HttpModel(client, new("sample"), new Uri("http://localhost:11434/"), ollama);

        var deltas = new List<Delta>();

        var call = new Call(BuiltinToolNames.ReadFile, """{"path":"a"}""");

        var invocation = new Message("assistant", "Display only") { Invocation = call };

        var result = new Message("user", "Localized result") { Receipt = new(call.Name, ToolResultCode.Success) };

        var input = new ModelInput([new("user", "test"), invocation, result], [new(BuiltinToolNames.ReadFile, "read")], 500);

        await foreach (var delta in model.StreamAsync(input, default))
        {
            deltas.Add(delta);
        }

        Assert.Contains(deltas, d => d.Call?.Name == BuiltinToolNames.ReadFile && d.Call.Get("path") == "a");

        Assert.Contains(deltas, d => d.OutputTokens == 2);
    }
}
