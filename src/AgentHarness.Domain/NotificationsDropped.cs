namespace AgentHarness.Domain;

/// <summary>Records the notifications dropped transition.</summary>
public sealed record NotificationsDropped(int Count) : SessionFact;
