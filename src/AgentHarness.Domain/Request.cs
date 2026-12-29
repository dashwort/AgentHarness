using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>An objective and its optional execution limits.</summary>
public record Request(string Id, string Objective, Limits? Limits = null)
{
    /// <summary>Gets the explicit checks that the model cannot waive.</summary>
    public ImmutableArray<VerificationRequirement> Requirements
    {
        get; init;
    } = [];

    /// <summary>Gets prior user and assistant turns for a new conversation run.</summary>
    public ImmutableArray<Message> Conversation { get; init; } = [];

    /// <summary>Gets the checklist policy for this task.</summary>
    public PlanningMode Planning
    {
        get; init;
    }
}
