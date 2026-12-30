using AgentHarness.Protocol;
using AgentHarness.Application;
using AgentHarness.Composition;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using AgentHarness.Tests.Models;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class ObserverIsolationTests : IExecutionObserver, IDisposable
{
    private bool _disposed;

    public void Dispose() => _disposed = true;

    [Fact]
    public async Task DroppedEventsSurviveAResumedAttempt()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var options = new RuntimeOptions(root.CreateSubdirectory("project").FullName,
                root.CreateSubdirectory("state").FullName, new(), new(), []);

            var factory = new RuntimeFactory(options);

            var model = new ScenarioModel(new("partial"), new("still partial"));

            await using (var first = await factory.ComposeAsync("job", model, default, this))
            {
                var result = await first.Runner.RunAsync(new("job", "check")
                {
                    Requirements = [new("echo ok")]
                });

                Assert.Equal(2, result.DroppedEvents);
            }

            Assert.False(_disposed);

            await using var next = await factory.ComposeAsync("job", model, default, this);

            var resumed = await next.Runner.ResumeAsync("job");

            Assert.Equal(4, resumed.DroppedEvents);

            Assert.Equal(4, (await next.InspectAsync("job", default))?.DroppedEvents);

            Assert.Equal(2, model.Inputs.Count);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task ThrowingDecoratorPreventsStartup()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var home = root.CreateSubdirectory("state").FullName;

            var options = new RuntimeOptions(root.CreateSubdirectory("project").FullName, home, new(), new(), [])
            {
                Decorate = (_, _) => throw new InvalidOperationException("Decorator failed")
            };

            var model = new ScenarioModel();

            var factory = new RuntimeFactory(options);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => factory.ComposeAsync("job", model, default));

            Assert.Equal("Decorator failed", error.Message);

            Assert.Empty(model.Inputs);

            Assert.Empty(Directory.EnumerateFiles(home, "trace.jsonl", SearchOption.AllDirectories));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task DisposingOneSessionOnlyFlushesItsOwnTrace()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var folder = root.CreateSubdirectory("workspace").FullName;

            var home = root.CreateSubdirectory("state").FullName;

            var factory = new RuntimeFactory(new(folder, home, new(), new(), []));

            var model = new ScenarioModel(new("first"), new("second"));

            await using (var other = await factory.ComposeAsync("b", model, default, this))
            {
                await using (var session = await factory.ComposeAsync("a", model, default, this))
                {
                    await session.Runner.RunAsync(new("a", "one"));
                }

                var trace = File.ReadAllText(Path.Combine(home, "runs", "a", "trace.jsonl"));

                Assert.Contains("finished", trace);

                var result = await other.Runner.RunAsync(new("b", "two"));

                Assert.Equal("second", result.Answer);

                Assert.Equal(2, result.DroppedEvents);

                Assert.Equal(trace, File.ReadAllText(Path.Combine(home, "runs", "a", "trace.jsonl")));

                Assert.Equal(2, (await other.InspectAsync("b", default))?.DroppedEvents);
            }

            Assert.Contains("finished", File.ReadAllText(Path.Combine(home, "runs", "b", "trace.jsonl")));
        }
        finally
        {
            root.Delete(true);
        }
    }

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
