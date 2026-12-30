using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using System.Runtime.CompilerServices;

namespace AgentHarness.Tests.Runtime;

internal sealed class ScenarioModel(params Delta[] responses) : IModelProvider
{
    public Capabilities Capabilities => new("fixture");

    internal List<ModelInput> Inputs { get; } = [];

    public async IAsyncEnumerable<Delta> StreamAsync(ModelInput input, [EnumeratorCancellation] CancellationToken token)
    {
        await Task.Yield();

        Inputs.Add(input);

        yield return responses[Inputs.Count - 1];
    }
}
