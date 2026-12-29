using System.Runtime.CompilerServices;
using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

internal sealed class OptionalDiscoveryModel : IModelProvider
{
    public Capabilities Capabilities => new();

    internal List<ModelInput> Inputs { get; } = [];

    public async IAsyncEnumerable<Delta> StreamAsync(ModelInput input, [EnumeratorCancellation] CancellationToken token)
    {
        await Task.CompletedTask;

        Inputs.Add(input);

        var call = Inputs.Count switch
        {
            1 => new Call("read_file", """{"path":"a.txt"}"""),
            2 => new Call("search_tools", """{"query":"search_skills"}"""),
            3 => new Call("search_skills", """{"query":"example"}"""),
            _ => null
        };

        if (call != null)
        {
            yield return new(Call: call);

            yield break;
        }

        yield return new("done");
    }
}
