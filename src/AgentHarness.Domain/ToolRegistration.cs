namespace AgentHarness.Domain;

/// <summary>Trusted host settings for one enabled tool. Grouping is opt-in for independent inspections.</summary>
public sealed record ToolRegistration(string? ResourceField = null, bool IndependentRead = false,
    bool Workspace = false, ToolPurpose Purpose = ToolPurpose.Other, ToolApproval Approval = ToolApproval.Host);
