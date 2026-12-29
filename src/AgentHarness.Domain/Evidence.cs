namespace AgentHarness.Domain;

/// <summary>Records observed execution without trusting model assertions or result prose.</summary>
public sealed record Evidence(int Action, string Tool, ToolEffect Effect, string? Resource,
    ToolResultCode Result, int? ExitCode, string? OutputReference, DateTimeOffset ObservedAt);
