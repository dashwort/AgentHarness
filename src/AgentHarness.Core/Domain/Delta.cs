namespace AgentHarness.Core.Domain;

/// <summary>A streamed model response fragment.</summary>
public record Delta(string Text = "", Call? Call = null, int? InputTokens = null, int? OutputTokens = null, string? ReasoningSummary = null);
