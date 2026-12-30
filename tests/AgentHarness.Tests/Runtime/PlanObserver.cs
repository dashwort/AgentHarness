using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

internal sealed class PlanObserver(RunnerStore store) : IExecutionObserver
{
    public List<bool> Checkpoints { get; } = [];

    public ValueTask ObserveAsync(Event item, CancellationToken token)
    {
        if (item.Kind == "plan")
        {
            Checkpoints.Add(store.State?.Plan == item.Plan && store.State?.Pending == null);
        }

        return ValueTask.CompletedTask;
    }
}
