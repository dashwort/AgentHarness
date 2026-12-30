using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Adapters.Tools;

internal sealed class ToolExecution(OutputStore store)
{
    internal async ValueTask<Output> ExecuteAsync(HostTool entry, Call call, CancellationToken token)
    {
        try
        {
            var result = await DispatchAsync(entry, call, token);

            return result;
        }
        catch (Exception error) when (error is not OperationCanceledException && CanChangeResources(entry))
        {
            var unknown = Output.Unknown("Tool outcome unknown. Inspect the workspace before continuing.");

            return unknown;
        }
    }

    private static bool CanChangeResources(HostTool entry)
    {
        bool mutating = entry.Definition.Effect is ToolEffect.Unknown or ToolEffect.Command or ToolEffect.Write;

        bool uncertain = entry.AllowInFullAccess || mutating;

        return uncertain;
    }

    private async ValueTask<Output> DispatchAsync(HostTool entry, Call call, CancellationToken token)
    {
        var output = await entry.Handler(call, token);

        if (entry.Definition.Registration.Purpose is ToolPurpose.Read or ToolPurpose.ReadOutput or ToolPurpose.Discover)
        {
            return output;
        }

        var prepared = await store.PrepareOutput(output, token);

        return prepared;
    }
}
