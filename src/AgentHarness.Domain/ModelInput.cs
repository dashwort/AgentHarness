using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>The messages and tools supplied to a model.</summary>
public record ModelInput(ImmutableArray<Message> Messages, ImmutableArray<Tool> Tools, int MaxOutput)
{
    /// <summary>Identifies messages that contain recorded tool calls.</summary>
    public ImmutableArray<int> ToolCallIndices
    {
        get;
        init;
    } = [];
}
