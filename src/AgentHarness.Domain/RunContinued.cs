namespace AgentHarness.Domain;

/// <summary>Records the run continued transition.</summary>
public sealed record RunContinued(Limits? HostLimits = null) : SessionFact;
