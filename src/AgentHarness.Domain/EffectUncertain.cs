namespace AgentHarness.Domain;

/// <summary>Records the effect uncertain transition.</summary>
public sealed record EffectUncertain(string Detail) : SessionFact;
