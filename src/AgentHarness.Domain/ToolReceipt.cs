namespace AgentHarness.Domain;

/// <summary>Identifies an observation independently of the text shown to the model.</summary>
public sealed record ToolReceipt(string Name, ToolResultCode Code, string? Reference = null);
