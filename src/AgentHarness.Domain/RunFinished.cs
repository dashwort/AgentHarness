namespace AgentHarness.Domain;

/// <summary>Records the run finished transition.</summary>
public sealed record RunFinished(Reason Reason, int Dropped) : SessionFact;
