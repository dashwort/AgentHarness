using System.Collections.Immutable;

namespace AgentHarness.Core.Domain;

/// <summary>The messages and tools supplied to a model.</summary>
public record ModelInput(ImmutableArray<Message> Messages, ImmutableArray<Tool> Tools, int MaxOutput)
{
    /// <summary>Gets explicit tool call indices, or a default array for legacy inputs.</summary>
    public ImmutableArray<int> ToolCallIndices
    {
        get;
        init;
    }
}
