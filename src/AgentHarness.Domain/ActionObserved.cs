using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>Records the action observed transition.</summary>
public sealed record ActionObserved(Evidence Observation, Message Request, Message Response, ImmutableArray<string> Discovered, long ElapsedTicks, string Reminder, bool Refused, string? Snapshot = null,
    RuntimeReminder Guidance = RuntimeReminder.None) : SessionFact;
