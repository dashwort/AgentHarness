using AgentHarness.Core.Domain;

namespace AgentHarness.Adapters.Tools;

internal record ToolSpec(string Name, string Description, string Fields, ToolAccess Access, bool Initial,
    Func<Toolbox, Call, CancellationToken, ValueTask<Output>> Invoke);
