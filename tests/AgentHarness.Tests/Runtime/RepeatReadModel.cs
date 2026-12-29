using System.Runtime.CompilerServices;
using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

sealed class RepeatReadModel : IModelProvider
{
    private int _turn;

    public Capabilities Capabilities => new();

    public async IAsyncEnumerable<Delta> StreamAsync(ModelInput input, [EnumeratorCancellation] CancellationToken token)
    {
        await Task.CompletedTask;

        if (_turn++ < 2)
        {
            yield return new(Call: new(BuiltinToolNames.ReadFile, """{"path":"a"}"""));

            yield break;
        }

        bool guided = input.Messages.Any(m => m.Text.Contains("unchanged result"));

        yield return new(guided ? "guided" : "missing");
    }
}
