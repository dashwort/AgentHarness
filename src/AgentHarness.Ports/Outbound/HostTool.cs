using AgentHarness.Domain;

namespace AgentHarness.Ports.Outbound;

/// <summary>Provides host tool for the agent runtime.</summary>
public record HostTool(Tool Definition, Func<Call, CancellationToken, ValueTask<Output>> Handler,
    bool AllowInFullAccess = false);
