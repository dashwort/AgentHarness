using AgentHarness.Protocol;
using AgentHarness.Application;
using AgentHarness.Composition;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using AgentHarness.Tests.Models;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class ObserverIsolationTests : IExecutionObserver
{
    [Fact]
    public async Task StudioObserverCannotReplacePrivateSessionTrace()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var folder = root.CreateSubdirectory("workspace").FullName;

            var home = root.CreateSubdirectory("state").FullName;

            var factory = new RuntimeFactory(new(folder, home, new(), new(), []));

            var model = RecordedResponses.From([new("private reply")]);

            await using (var runtime = await factory.ComposeAsync("test", model, default, this))
            {
                var result = await runtime.Runner.RunAsync(new("test", "private objective"));

                Assert.Equal(1, result.Metrics.ModelCalls);
            }

            var trace = File.ReadAllText(Path.Combine(home, "runs", "test", "trace.jsonl"));

            Assert.Contains("finished", trace);

            Assert.DoesNotContain("private", trace);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task TraceFailureDoesNotRepeatModelCalls()
    {
        var model = RecordedResponses.From([new("first"), new("duplicate")]);

        var tools = new RunnerCounter();

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()), this);

        var state = await runner.RunAsync(new("trace", "reply"));

        Assert.Equal("first", state.Answer);

        Assert.Equal(1, state.Metrics.ModelCalls);

        Assert.Equal(0, state.Metrics.Retries);
    }

    [Fact]
    public async Task FinalEventFailureIsCounted()
    {
        var tools = new RunnerCounter();

        var model = RecordedResponses.From([new("one")]);

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()), this);

        var result = await runner.RunAsync(new("final", "reply"));

        Assert.Equal(2, result.DroppedEvents);
    }

    public ValueTask ObserveAsync(Event item, CancellationToken token)
    {
        if (item.Kind is "delta" or "finished")
        {
            throw new IOException("Trace storage unavailable.");
        }

        return ValueTask.CompletedTask;
    }
}
