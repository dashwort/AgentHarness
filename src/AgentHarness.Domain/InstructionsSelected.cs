namespace AgentHarness.Domain;

/// <summary>Records the instructions selected transition.</summary>
public sealed record InstructionsSelected(string[] Files) : SessionFact;
