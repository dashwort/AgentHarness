using System.Collections.Immutable;

namespace AgentHarness.Core.Domain;

/// <summary>The persisted state of an agent session.</summary>
public record State(Request Request, string Permissions, string Model, ImmutableArray<Message> History,
    ImmutableArray<string> Discovered, Metrics Metrics, Call? Pending = null, Reason? Stop = null,
    string Answer = "", string? LastAction = null, int Repeated = 0, string Decisions = "", string Unresolved = "")
{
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
