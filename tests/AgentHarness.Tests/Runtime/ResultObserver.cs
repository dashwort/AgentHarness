using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

internal sealed class ResultObserver(Action action) : IExecutionObserver
{
    public ValueTask ObserveAsync(Event item, CancellationToken token)
    {
        if (item.Kind == "tool_result")
        {
            action();
        }

        return ValueTask.CompletedTask;
    }
}
