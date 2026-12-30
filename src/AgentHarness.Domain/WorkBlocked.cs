namespace AgentHarness.Domain;

/// <summary>Records the work blocked transition.</summary>
public sealed record WorkBlocked(string Reason) : SessionFact;
