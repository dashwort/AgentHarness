using AgentHarness.Adapters.Models;
using AgentHarness.Adapters.Models.Providers;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using AgentHarness.Tests.Models;
using System.Text.Json;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class ProviderTrustTests
{
    [Theory]
    [InlineData("ollama", 2048)]
    [InlineData("ollama", 18000)]
    [InlineData("compatible", 2048)]
    [InlineData("compatible", 18000)]
    [InlineData("responses", 2048)]
    [InlineData("responses", 18000)]
    [InlineData("anthropic", 2048)]
    [InlineData("anthropic", 18000)]
    [InlineData("text", 2048)]
    [InlineData("text", 18000)]
    public async Task SessionAndToolDataNeverEnterSystemMessages(string transport, int budget)
    {
        var frame = UntrustedContextTests.Build(budget);

        var input = frame.Input with
        {
            Tools = [new("inspect", "schema-marker")]
        };

        var body = await Request(transport, input);

        using var json = JsonDocument.Parse(body);

        var root = json.RootElement;

        var system = transport switch
        {
            "anthropic" => root.GetProperty("system").GetString(),
            "responses" => root.GetProperty("input")[0].GetProperty("content").GetString(),
            _ => root.GetProperty("messages")[0].GetProperty("content").GetString()
        };

        Assert.DoesNotContain("marker", system);

        Assert.Contains("failure-marker", body);

        Assert.Contains("decision-marker", body);

        Assert.Contains("resolution-marker", body);

        Assert.Contains("plan-marker", body);

        Assert.Contains("schema-marker", body);
    }

    private static async Task<string> Request(string transport, ModelInput input)
    {
        var response = transport switch
        {
            "responses" => """data: {"type":"response.completed","response":{}}""",
            "anthropic" => """data: {"type":"message_stop"}""",
            "ollama" => """{"done":true,"message":{"role":"assistant","content":"ok"}}""",
            _ => "data: [DONE]"
        };

        using var handler = new SequenceHandler(response + "\n\n");

        using var http = new HttpClient(handler);

        var uri = new Uri("http://localhost/");

        IModelProvider provider = transport switch
        {
            "responses" => new OpenAiResponsesModel(http, new("mock"), uri, "test"),
            "anthropic" => new AnthropicModel(http, new("mock"), uri, "test"),
            _ => new HttpModel(http, new("mock", Structured: transport != "text"), uri, transport == "ollama")
        };

        await foreach (var _ in provider.StreamAsync(input, default))
        {
            Assert.Single(handler.Requests);
        }

        var body = Assert.Single(handler.Requests);

        return body;
    }
}
