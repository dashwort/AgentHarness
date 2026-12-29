using System.Text.Json.Serialization;

namespace AgentHarness.Core.Domain;

/// <summary>A message sent to or received from the model.</summary>
public record Message(string Role, string Text)
{
    /// <summary>Gets the provider identity associated with a tool call, when available.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProviderCallId
    {
        get; init;
    }
}
