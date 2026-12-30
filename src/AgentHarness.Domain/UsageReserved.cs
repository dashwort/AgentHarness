namespace AgentHarness.Domain;

/// <summary>Records the provisional charge before one physical request.</summary>
public sealed record UsageReserved(Metrics Metrics) : SessionFact;
