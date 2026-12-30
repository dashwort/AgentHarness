using AgentHarness.Adapters.Models;
using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Protocol;
using AgentHarness.Tests.Runtime;
using System.Text.Json;
using Xunit;

namespace AgentHarness.Tests.Models;

public sealed class AttemptSettlementTests
{
    private static readonly Uri Endpoint = new("http://localhost");

    [Fact]
    public async Task RetryUsesRemainingOutputAllowanceOnly()
    {
        const string partial = """{"message":{"content":"lost"},"done":false,"prompt_eval_count":100,"eval_count":6}""";

        const string answer = """{"message":{"content":"done"},"done":true,"prompt_eval_count":100,"eval_count":2}""";

        using var handler = new SequenceHandler(partial, answer);

        using var client = new HttpClient(handler);

        var runner = Runner(client, new("fixture", InputPerMillion: 0, OutputPerMillion: 1), new());

        var result = await runner.RunAsync(new("retry", "reply", new(Cost: 0.000010m)));

        Assert.Equal(Reason.Completed, result.Stop);

        Assert.Equal(2, handler.Requests.Count);

        using var json = JsonDocument.Parse(handler.Requests[1]);

        Assert.Equal(4, json.RootElement.GetProperty("options").GetProperty("num_predict").GetInt32());

        Assert.Equal(0.000008m, result.Metrics.Cost);

        Assert.Equal(1, result.Metrics.Retries);
    }

    [Fact]
    public async Task InterruptedAttemptWithoutUsageRetainsReservationOnRestart()
    {
        const string partial = """{"message":{"content":"lost"},"done":false}""";

        using var handler = new SequenceHandler(partial);

        using var client = new HttpClient(handler);

        var caps = new Capabilities("fixture", InputPerMillion: 0, OutputPerMillion: 1);

        var store = new RunnerStore();

        var state = await Runner(client, caps, store).RunAsync(new("resume", "hello", new(Cost: 0.0001m)));

        Assert.Equal(Reason.CostLimit, state.Stop);

        Assert.Equal(0.0001m, state.Metrics.Cost);

        var resumed = await Runner(client, caps, store).ResumeAsync("resume");

        Assert.Equal(Reason.CostLimit, resumed.Stop);

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task MissingPricingWithCostLimitPreventsRequest()
    {
        using var handler = new SequenceHandler();

        using var client = new HttpClient(handler);

        var runner = Runner(client, new("fixture", InputPerMillion: 0), new());

        var result = await runner.RunAsync(new("unknown", "go", new(Cost: 1)));

        Assert.Equal(Reason.CostLimit, result.Stop);

        Assert.Empty(handler.Requests);
    }

    private static AgentRunner Runner(HttpClient client, Capabilities caps, RunnerStore store)
    {
        var protocol = new JsonModelProtocol();

        var model = new HttpModel(client, caps, Endpoint, true);

        var runner = new AgentRunner(model, new RunnerCounter(), store, protocol, new ContextManager(protocol));

        return runner;
    }
}
