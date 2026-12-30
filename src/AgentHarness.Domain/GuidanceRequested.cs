namespace AgentHarness.Domain;

/// <summary>Records the guidance requested transition.</summary>
public sealed record GuidanceRequested(string Text, RuntimeReminder Reminder = RuntimeReminder.None) : SessionFact;
