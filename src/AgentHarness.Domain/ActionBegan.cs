namespace AgentHarness.Domain;

/// <summary>Records the action began transition.</summary>
public sealed record ActionBegan(Call Call, Operation Intent, string Key, int Repetitions) : SessionFact;
