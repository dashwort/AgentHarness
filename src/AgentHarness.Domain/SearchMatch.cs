namespace AgentHarness.Domain;

/// <summary>A one-based line matched by a search within the workspace.</summary>
public sealed record SearchMatch(string Path, int Line, string Text);
