using System.Collections.Immutable;

namespace AgentHarness.Core.Domain;

/// <summary>An objective and its optional execution limits.</summary>
public record Request(string Id, string Objective, Limits? Limits = null)
{
    /// <summary>Gets prior user and assistant turns for a new conversation run.</summary>
    public ImmutableArray<Message> Conversation { get; init; } = [];

    /// <summary>Requires a persistent plan for this task.</summary>
    public bool RequirePlan
    {
        get; init;
    }
}
