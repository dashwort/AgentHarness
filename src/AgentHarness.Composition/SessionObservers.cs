using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Composition;

internal sealed class SessionObservers(IExecutionObserver trace, IExecutionObserver? client) : IExecutionObserver
{
    public async ValueTask ObserveAsync(Event item, CancellationToken token)
    {
        try
        {
            await trace.ObserveAsync(item, token);
        }
        finally
        {
            if (client != null)
            {
                await client.ObserveAsync(item, token);
            }
        }
    }
}
