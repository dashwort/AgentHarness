using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

internal sealed class WaitingObserver(string folder) : IExecutionObserver
{
    public async ValueTask ObserveAsync(Event item, CancellationToken token)
    {
        if (item.Kind == "tool")
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "ready"), "", token);

            await Task.Delay(TimeSpan.FromMinutes(1), token);
        }
    }
}
