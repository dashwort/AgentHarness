using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

class RunnerLoopModel : IModelProvider
{
    public Capabilities Capabilities => new();

    public async IAsyncEnumerable<Delta> StreamAsync(ModelInput input,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        await Task.Yield();

        yield return new Delta(Call: new Call("count"));
    }
}
