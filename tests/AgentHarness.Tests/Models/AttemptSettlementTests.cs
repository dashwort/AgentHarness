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
    public void NewDefaultsRespectSmallerWindowsAndSavedLimits()
    {
        var limits = new Limits();

        Assert.Equal(4096, limits.Output);

        Assert.Equal(limits.Output, new ModelProfile().Output);

        var budget = new AttemptBudget(limits, new(Window: 2048), 500);

        Assert.Equal(1548, budget.Admit(new(), limits.Output).Output);

        Assert.Equal(256, limits.Tighten(new(Output: 256)).Output);

        Assert.Equal(2048, limits.OnResume(new(Output: 2048), new(Output: 2048)).Output);
    }

    [Fact]
    public async Task LengthWithoutUsageChargesTheAdmissionAndTracesTheFinish()
    {
        var folder = Directory.CreateTempSubdirectory();

        try
        {
            await RecordLength(folder.FullName);

            var rows = File.ReadAllLines(Path.Combine(folder.FullName, "trace.jsonl"));

            using var usage = JsonDocument.Parse(Assert.Single(rows, row => row.Contains("\"usage\"")));

            Assert.Equal(71, usage.RootElement.GetProperty("admittedOutput").GetInt32());

            Assert.Equal("Length", usage.RootElement.GetProperty("modelFinish").GetString());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static async Task RecordLength(string folder)
    {
        var delta = new Delta(InputTokens: 13) { Finish = ModelFinish.Length };

        var protocol = new JsonModelProtocol();

        var model = new ScenarioModel(delta);

        await using var trace = new AgentHarness.Adapters.SessionStorage.SessionTrace(folder);

        var runner = new AgentRunner(model, new RunnerCounter(), new RunnerStore(), protocol, new ContextManager(protocol), trace);

        var state = await runner.RunAsync(new("length", "reply", new(Tokens: 5000, Output: 71, Retries: 0)));

        Assert.Equal(Reason.OutputLimit, state.Stop);

        Assert.Equal(71, state.Metrics.OutputTokens);

        Assert.Equal(1, state.Metrics.EstimatedAttempts);
    }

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

    [Theory]
    [InlineData(3, null, Reason.Completed)]
    [InlineData(4, null, Reason.OutputLimit)]
    [InlineData(3, 3, Reason.Completed)]
    [InlineData(3, 4, Reason.OutputLimit)]
    public async Task CapUsesSettledAttemptOutput(int actual, int? reported, Reason expected)
    {
        var delta = new Delta(new string('x', actual * 3), InputTokens: 11, OutputTokens: reported);

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(RecordedResponses.From([delta]), new RunnerCounter(), new RunnerStore(), protocol, new ContextManager(protocol));

        var result = await runner.RunAsync(new("cap", "reply", new(Output: 3)));

        Assert.Equal(expected, result.Stop);

        Assert.Equal(reported ?? actual, result.Metrics.OutputTokens);

        Assert.Equal(reported.HasValue ? 0 : 1, result.Metrics.EstimatedAttempts);

        Assert.Equal(expected == Reason.Completed ? delta.Text : "", result.Answer);
    }

    [Theory]
    [InlineData(0, 1, Reason.TurnLimit)]
    [InlineData(1, 0, Reason.OutputLimit)]
    public async Task UnreportedCallArgumentsCountBeforeDispatch(int excess, int expectedCalls, Reason stop)
    {
        var call = new Call("count", Wire.Encode(new
        {
            data = new string('a', 300)
        }));

        var tools = new RunnerCounter();

        var protocol = new JsonModelProtocol();

        int cap = TextBudget.Estimate(protocol.Encode(call)) - excess;

        var model = RecordedResponses.From([new(Call: call, InputTokens: 1)]);

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

        var result = await runner.RunAsync(new("cap", "count", new(Turns: 1, Output: cap)));

        Assert.Equal(stop, result.Stop);

        Assert.Equal(expectedCalls, tools.Count);

        Assert.Equal(cap + excess, result.Metrics.OutputTokens);
    }

    private static AgentRunner Runner(HttpClient client, Capabilities caps, RunnerStore store)
    {
        var protocol = new JsonModelProtocol();

        var model = new HttpModel(client, caps, Endpoint, true);

        var runner = new AgentRunner(model, new RunnerCounter(), store, protocol, new ContextManager(protocol));

        return runner;
    }
}
