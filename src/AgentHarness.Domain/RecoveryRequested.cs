namespace AgentHarness.Domain;

/// <summary>Records the recovery requested transition.</summary>
public sealed record RecoveryRequested(RecoveryDecision Decision, DateTimeOffset At) : SessionFact;
