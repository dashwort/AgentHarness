namespace AgentHarness.Domain;

/// <summary>Durable intent bound to the exact call shown to the operator.</summary>
public sealed record Operation(string Id, ToolEffect Effect, string? Resource, string? ProviderCallId, string Capability, WorkspaceSnapshot? Before = null);
