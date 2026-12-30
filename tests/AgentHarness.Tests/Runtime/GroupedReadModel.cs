using System.Runtime.CompilerServices;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

sealed class GroupedReadModel(params Call[] calls) : IModelProvider
{
    private int _turn;

    public int ReadTurns
    {
        get; init;
    } = 1;

    public Capabilities Capabilities => new();

    public Call[]? FinalBatch
    {
        get; init;
    }

    public async IAsyncEnumerable<Delta> StreamAsync(ModelInput input, [EnumeratorCancellation] CancellationToken token)
    {
        await Task.CompletedTask;

        if (_turn++ < ReadTurns)
        {
            var batch = calls;

            if (_turn == ReadTurns && FinalBatch != null)
            {
                batch = FinalBatch;
            }

            foreach (var call in batch)
            {
                yield return new(Call: call with
                {
                    ProviderCallId = Guid.NewGuid().ToString("N")
                });
            }

            yield break;
        }

        yield return new("done");
    }
}
