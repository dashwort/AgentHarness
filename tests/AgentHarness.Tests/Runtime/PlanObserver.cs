using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

internal sealed class PlanObserver(RunnerStore store) : IExecutionObserver
{
    public List<(Event Item, State? Saved)> Observed { get; } = [];

    public List<bool> Checkpoints { get; } = [];

    public ValueTask ObserveAsync(Event item, CancellationToken token)
    {
        Observed.Add((item, store.State));

        if (item.Kind == "plan")
        {
            Checkpoints.Add(store.State?.Plan == item.Plan && store.State?.Pending == null);
        }

        return ValueTask.CompletedTask;
    }
}
