namespace AgentHarness.Domain;

/// <summary>A tool name and its JSON arguments.</summary>
public record Call(string Name, string Arguments = "{}")
{
    /// <summary>Gets the optional provider identity used to replay a tool result.</summary>
    public string? ProviderCallId
    {
        get; init;
    }
}
