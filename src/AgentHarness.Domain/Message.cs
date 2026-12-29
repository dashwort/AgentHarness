namespace AgentHarness.Domain;

/// <summary>A message sent to or received from the model.</summary>
public record Message(string Role, string Text)
{
    /// <summary>Gets the observation metadata on a tool result.</summary>
    public ToolReceipt? Receipt
    {
        get; init;
    }

    /// <summary>Gets the provider identity associated with a tool call, when available.</summary>
    public string? ProviderCallId
    {
        get; init;
    }
}
