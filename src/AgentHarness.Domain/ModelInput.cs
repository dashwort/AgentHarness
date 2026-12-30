using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>The messages and tools supplied to a model.</summary>
public record ModelInput(ImmutableArray<Message> Messages, ImmutableArray<Tool> Tools, int MaxOutput)
{
    /// <summary>Use text tool syntax for an admitted fallback attempt.</summary>
    public bool TextTools
    {
        get; init;
    }
}
