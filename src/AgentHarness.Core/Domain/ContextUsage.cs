namespace AgentHarness.Core.Domain;

/// <summary>Describes the estimated context for a model request.</summary>
public record ContextUsage(int EstimatedTokens, int Window, int MaxOutput, bool Compacted);
