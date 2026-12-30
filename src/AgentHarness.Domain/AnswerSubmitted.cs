namespace AgentHarness.Domain;

/// <summary>Records the answer submitted transition.</summary>
public sealed record AnswerSubmitted(string Text) : SessionFact;
