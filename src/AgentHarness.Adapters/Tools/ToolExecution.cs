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
            var unknown = new Output("Tool outcome unknown. Inspect the workspace before continuing.", Failed: true)
            {
                Uncertain = true
            };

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

        if (call.Name is BuiltinToolNames.ReadFile or BuiltinToolNames.GetOutput or BuiltinToolNames.SearchTools)
        {
            return output;
        }

        var prepared = await store.PrepareOutput(output, token);

        return prepared;
    }
}
