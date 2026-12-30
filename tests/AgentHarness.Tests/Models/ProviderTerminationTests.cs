using AgentHarness.Adapters.Models;
using AgentHarness.Adapters.Models.Providers;
using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using AgentHarness.Protocol;
using AgentHarness.Tests.Runtime;
using Xunit;

namespace AgentHarness.Tests.Models;

public sealed class ProviderTerminationTests
{
    private static readonly Uri Endpoint = new("http://localhost");

    [Fact]
    public async Task ExplicitUsageBeyondGrantedOutputCannotDispatch()
    {
        const string body = """{"message":{"tool_calls":[{"function":{"name":"count","arguments":{}}}]},"done":true,"done_reason":"stop","eval_count":110}""";

        using var handler = new SequenceHandler(body);

        using var client = new HttpClient(handler);

        var model = new HttpModel(client, new("test"), Endpoint, true);

        var tools = new RunnerCounter();

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

        var result = await runner.RunAsync(new("test", "Count", new(Output: 100)));

        Assert.Equal(0, tools.Count);

        Assert.Equal(Reason.OutputLimit, result.Stop);

        Assert.Equal(110, result.Metrics.OutputTokens);

        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("chat", "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"name\":\"count\",\"arguments\":\"{}\"}}]}}]}\n\ndata: [DONE]\n", "ModelInterrupted")]
    [InlineData("chat", "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"name\":\"count\",\"arguments\":\"{}\"}}]},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n", "ModelInterrupted")]
    [InlineData("ollama", """{"message":{"content":"The answer is"},"done_reason":"length","done":true}""", "OutputLimit")]
    [InlineData("chat", "data: {\"choices\":[{\"delta\":{\"content\":\"unfinished\"},\"finish_reason\":\"length\"}]}\n\ndata: [DONE]\n", "OutputLimit")]
    [InlineData("chat", "data: {\"choices\":[{\"delta\":{\"refusal\":\"no\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n", "ModelRefusal")]
    [InlineData("responses", "data: {\"type\":\"response.incomplete\",\"response\":{\"incomplete_details\":{\"reason\":\"max_output_tokens\"},\"usage\":{\"input_tokens\":10,\"output_tokens\":20}}}\n", "OutputLimit")]
    [InlineData("responses", "data: {\"type\":\"response.refusal.delta\",\"delta\":\"no\"}\ndata: {\"type\":\"response.completed\",\"response\":{}}\n", "ModelRefusal")]
    [InlineData("anthropic", "data: {\"type\":\"content_block_delta\",\"delta\":{\"text\":\"partial\"}}\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"max_tokens\"},\"usage\":{\"output_tokens\":3}}\ndata: {\"type\":\"message_stop\"}\n", "OutputLimit")]
    [InlineData("anthropic", "data: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"refusal\"},\"usage\":{\"output_tokens\":3}}\ndata: {\"type\":\"message_stop\"}\n", "ModelRefusal")]
    [InlineData("chat", "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"name\":\"count\",\"arguments\":\"{}\"}}]},\"finish_reason\":\"length\"}]}\n\ndata: [DONE]\n", "OutputLimit")]
    public async Task IncompleteOrRefusedOutputCannotFinishOrDispatch(string transport, string body, string reason)
    {
        using var handler = new SequenceHandler(body);

        using var client = new HttpClient(handler);

        IModelProvider model = transport switch
        {
            "anthropic" => new AnthropicModel(client, new("test"), Endpoint, null),
            "responses" => new OpenAiResponsesModel(client, new("test"), Endpoint),
            _ => new HttpModel(client, new("test"), Endpoint, transport == "ollama")
        };

        var tools = new RunnerCounter();

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

        var result = await runner.RunAsync(new("test", "Reply"));

        Assert.Equal(0, tools.Count);

        Assert.Equal(reason, result.Stop.ToString());

        Assert.Equal(TaskOutcome.Partial, result.Outcome);

        Assert.Single(handler.Requests);

        if (transport == "responses" && reason == "OutputLimit")
        {
            Assert.Equal(20, result.Metrics.OutputTokens);
        }
    }
}
