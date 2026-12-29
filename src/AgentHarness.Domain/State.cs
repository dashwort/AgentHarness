using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>The persisted state of an agent session.</summary>
public record State(Request Request, string Permissions, string Model, ImmutableArray<Message> History,
    ImmutableArray<string> Discovered, Metrics Metrics, Call? Pending = null, Reason? Stop = null,
    string Answer = "", string? LastAction = null, int Repeated = 0, string Decisions = "", string Unresolved = "")
{
    /// <summary>Gets the cumulative denial count acknowledged by the operator.</summary>
    public int AcknowledgedDenials
    {
        get; init;
    }

    /// <summary>Gets explicit recovery decisions, including incremental budget increases.</summary>
    public ImmutableArray<RecoveryDecision> Recoveries
    {
        get; init;
    } = [];

    /// <summary>Gets the number of observer notifications that failed during execution.</summary>
    public int DroppedEvents
    {
        get; init;
    }

    /// <summary>Gets the observed actions, separate from conversational history.</summary>
    public ImmutableArray<Evidence> Evidence
    {
        get; init;
    } = [];

    /// <summary>Gets the independently determined result when execution stops.</summary>
    public TaskOutcome? Outcome
    {
        get; init;
    }

    /// <summary>Gets the task plan when plan enforcement is enabled.</summary>
    public TaskPlan? Plan
    {
        get; init;
    }

    /// <summary>Gets the applicable workspace instruction files.</summary>
    public string[] InstructionFiles
    {
        get; init;
    } = [];
}
