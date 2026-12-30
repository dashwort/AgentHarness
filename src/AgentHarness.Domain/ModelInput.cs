using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>The messages and tools supplied to a model.</summary>
public record ModelInput(ImmutableArray<Message> Messages, ImmutableArray<Tool> Tools, int MaxOutput)
{
    /// <summary>When true, a fallback requires another request admitted by the runtime.</summary>
    public bool SingleAttempt
    {
        get; init;
    }

    /// <summary>Use text tool syntax for an admitted fallback attempt.</summary>
    public bool TextTools
    {
        get; init;
    }

    /// <summary>Identifies messages that contain recorded tool calls.</summary>
    public ImmutableArray<int> ToolCallIndices
    {
        get;
        init;
    } = [];
}
