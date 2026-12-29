using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

class RunnerCounter : IToolSet
{
    public string Summary => "test";

    public int Count;
    public bool Constant;
    public bool ThrowAfterEffect;
    public IReadOnlyList<Tool> Tools { get; init; } = [new("count", "count", Initial: true)];

    public ValueTask<Output> ExecuteAsync(Call call, CancellationToken token)
    {
        Count++;

        if (ThrowAfterEffect)
        {
            throw new IOException("Persistence failed after the action.");
        }

        int value = Count;

        if (Count > 0 && Constant)
        {
            value = 1;
        }

        ValueTask<Output> returnValue = ValueTask.FromResult(new Output(value.ToString()));

        return returnValue;
    }
}
