namespace AgentHarness.Domain;

/// <summary>A message sent to or received from the model.</summary>
public record Message(string Role, string Text)
{
    /// <summary>Gets the observation metadata on a tool result.</summary>
    public ToolReceipt? Receipt
    {
        get; init;
    }

    /// <summary>Gets the recorded invocation independently of its model-facing text.</summary>
    public Call? Invocation
    {
        get; init;
    }
}
