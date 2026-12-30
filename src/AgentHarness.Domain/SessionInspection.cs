namespace AgentHarness.Domain;

/// <summary>Read-only recovery information. Legacy checkpoints are never executable.</summary>
public sealed record SessionInspection(string Format, string Id, long? Revision, Reason? Stop, TaskOutcome? Outcome,
    Operation? PendingOperation, string? PendingTool, IReadOnlyList<RecoveryAction> AllowedRecovery, bool RequiresWorkspaceReview);
