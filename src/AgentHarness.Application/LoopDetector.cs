using AgentHarness.Ports.Outbound;
using AgentHarness.Domain;

namespace AgentHarness.Application;

internal sealed class LoopDetector(SessionCheckpoint session, IModelProtocol protocol, IToolRegistry registry)
{
    internal bool IsRepeatedCycle(Call call, string key, int count)
    {
        var repeated = RepeatPolicy.Repeated(session.Current, key, count, IsInspection(call.Name));

        return repeated;
    }

    internal bool IsInspection(string name)
    {
        bool read = registry.Tools.Any(tool => tool.Name == name && tool.Effect == ToolEffect.Inspect);

        return read;
    }

    internal bool RepeatedReads(Call[] calls)
    {
        var keys = calls.Select(protocol.ActionKey).ToArray();

        var repeated = RepeatPolicy.RepeatedReads(session.Current, keys);

        return repeated;
    }
}
