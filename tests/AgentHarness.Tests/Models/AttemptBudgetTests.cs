using AgentHarness.Adapters.Models;
using AgentHarness.Application;
using AgentHarness.Composition;
using AgentHarness.Domain;
using AgentHarness.Protocol;
using AgentHarness.Tests.Runtime;
using System.Text.Json;
using Xunit;

namespace AgentHarness.Tests.Models;

public sealed class AttemptBudgetTests
{
    private const string Done = """{"message":{"role":"assistant","content":"Done"},"done":true,"prompt_eval_count":300,"eval_count":10}""";

    private static readonly Uri Endpoint = new("http://localhost");

    [Fact]
    public async Task HostDefaultsCannotBeRelaxedAndPageSizeFollowsTighterRequest()
    {
        var folder = Directory.CreateTempSubdirectory();

        var work = folder.CreateSubdirectory("project").FullName;

        await File.WriteAllTextAsync(Path.Combine(work, "a"), new string('x', 4000));

        var limits = new Limits(Turns: 1, Output: 100, ToolChars: 400);

        var factory = new RuntimeFactory(new(work, Path.Combine(folder.FullName, "private"), new(), limits, []));

        foreach (var requested in new Limits?[] { null, new(Turns: 3, Output: 500, ToolChars: 100) })
        {
            const string read = """{"message":{"tool_calls":[{"function":{"name":"read_file","arguments":{"path":"a"}}}]},"done":true}""";

            using var handler = new SequenceHandler(read, Done);

            using var client = new HttpClient(handler);

            var model = new HttpModel(client, new("fixture"), Endpoint, true);

            var id = Guid.NewGuid().ToString("N");

            await using var session = await factory.ComposeAsync(id, model, default);

            var state = await session.Runner.RunAsync(new(id, "Read a", requested));

            Assert.Equal(Reason.TurnLimit, state.Stop);

            using var json = JsonDocument.Parse(Assert.Single(handler.Requests));

            Assert.Equal(100, json.RootElement.GetProperty("options").GetProperty("num_predict").GetInt32());

            Assert.Equal(1, state.Request.Limits!.Turns);

            Assert.Contains($"offset {requested?.ToolChars ?? 400}", state.History.Last().Text);
        }
    }

    [Fact]
    public void ResumingOnlyReappliesNewlyTightenedHostCeilings()
    {
        var original = new Limits(Turns: 2, Actions: 5, Tokens: 500, Output: 200, Cost: 1);

        var extended = new Limits(Turns: 4, Actions: 7, Tokens: 700, Output: 200, Cost: 2);

        Assert.Equal(extended, original.OnResume(original, extended));

        var current = new Limits(Turns: 1, Actions: 5, Tokens: 300, Output: 100, Cost: 0.5m);

        var effective = current.OnResume(original, extended);

        Assert.Equal(1, effective.Turns);

        Assert.Equal(7, effective.Actions);

        Assert.Equal(300, effective.Tokens);

        Assert.Equal(100, effective.Output);

        Assert.Equal(0.5m, effective.Cost);

        Assert.Equal(0.5m, current.OnResume(new Limits(), extended).Cost);

        Assert.Equal(current, current.OnResume(null, extended));
    }

    [Fact]
    public async Task InsufficientInputBudgetStopsBeforeAnyPhysicalRequest()
    {
        using var handler = new SequenceHandler(Done);

        using var client = new HttpClient(handler);

        var model = new HttpModel(client, new("fixture", InputPerMillion: 10, OutputPerMillion: 10), Endpoint, true);

        var result = await Run(model, new(Cost: 0.0001m));

        Assert.Equal(Reason.CostLimit, result.Stop);

        Assert.Empty(handler.Requests);

        Assert.Equal(0, result.Metrics.ModelCalls);
    }

    [Fact]
    public async Task PricesLimitOutputAndZeroCostProvidersRemainAvailable()
    {
        foreach (int price in new[] { 2, 0 })
        {
            using var handler = new SequenceHandler(Done);

            using var client = new HttpClient(handler);

            var model = new HttpModel(client, new("fixture", InputPerMillion: 0, OutputPerMillion: price), Endpoint, true);

            var result = await Run(model, new(Cost: price * 0.000020m));

            Assert.Equal(Reason.Completed, result.Stop);

            using var json = JsonDocument.Parse(Assert.Single(handler.Requests));

            Assert.Equal(price > 0 ? 20 : 2048, json.RootElement.GetProperty("options").GetProperty("num_predict").GetInt32());
        }
    }

    [Fact]
    public async Task NativeFallbackRequiresSeparateAdmissionAndAccounting()
    {
        const string empty = """{"message":{"content":""},"done":true,"prompt_eval_count":2999,"eval_count":1}""";

        foreach (int budget in new[] { 3000, 6000 })
        {
            using var handler = new SequenceHandler(empty, Done);

            using var client = new HttpClient(handler);

            var model = new HttpModel(client, new("fixture"), Endpoint, true);

            var result = await Run(model, new(Tokens: budget));

            Assert.Equal(budget == 3000 ? Reason.TokenLimit : Reason.Completed, result.Stop);

            Assert.Equal(budget / 3000, handler.Requests.Count);

            Assert.Equal(handler.Requests.Count, result.Metrics.ModelCalls);

            Assert.Equal(budget == 3000 ? 2999 : 3299, result.Metrics.InputTokens);
        }
    }

    private static Task<State> Run(HttpModel model, Limits limits)
    {
        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, new RunnerCounter(), new RunnerStore(), protocol, new ContextManager(protocol));

        var result = runner.RunAsync(new("budget", "Test", limits));

        return result;
    }
}
