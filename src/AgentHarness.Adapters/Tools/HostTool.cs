using AgentHarness.Core.Domain;

namespace AgentHarness.Adapters.Tools;

/// <summary>Provides host tool for the agent runtime.</summary>
public record HostTool(Tool Definition, Func<Call, CancellationToken, ValueTask<Output>> Handler,
    bool AllowInFullAccess = false);
