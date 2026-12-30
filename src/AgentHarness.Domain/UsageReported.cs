namespace AgentHarness.Domain;

/// <summary>Records the usage reported transition.</summary>
public sealed record UsageReported(Metrics Metrics) : SessionFact;
