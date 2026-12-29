using System.Runtime.CompilerServices;
using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using AgentHarness.Protocol;
using AgentHarness.Tests.Runtime;
using Xunit;

namespace AgentHarness.Tests.Models;

public sealed class InterruptedStreamTests : IModelProvider, IDisposable
{
    private readonly CancellationTokenSource _cancel = new();

    private bool _cancelAfterOutput;

    public Capabilities Capabilities { get; } = new("test", InputPerMillion: 1, OutputPerMillion: 2);

    public async IAsyncEnumerable<Delta> StreamAsync(ModelInput input, [EnumeratorCancellation] CancellationToken token)
    {
        await Task.Yield();

        yield return new("partial", InputTokens: 4998, OutputTokens: 2);

        if (_cancelAfterOutput)
        {
            _cancel.Cancel();

            token.ThrowIfCancellationRequested();
        }

        throw new EndOfStreamException();
    }

    public void Dispose()
    {
        _cancel.Dispose();
    }

    [Theory]
    [InlineData(false, Reason.TokenLimit)]
    [InlineData(true, Reason.Cancelled)]
    public async Task InterruptedAttemptsCountReportedUsageBeforeRetryOrResume(bool cancel, Reason expected)
    {
        _cancelAfterOutput = cancel;

        var store = new RunnerStore();

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(this, new RunnerCounter(), store, protocol, new ContextManager(protocol));

        var state = await runner.RunAsync(new("budget", "Say done", new Limits(Tokens: 5000)), _cancel.Token);

        Assert.Equal(expected, state.Stop);

        Assert.Equal(1, state.Metrics.ModelCalls);

        Assert.Equal(4998, state.Metrics.InputTokens);

        Assert.Equal(2, state.Metrics.OutputTokens);

        Assert.Equal(0.005002m, state.Metrics.Cost);

        var resumed = await runner.ResumeAsync("budget");

        Assert.Equal(Reason.TokenLimit, resumed.Stop);

        Assert.Equal(1, resumed.Metrics.ModelCalls);
    }
}
