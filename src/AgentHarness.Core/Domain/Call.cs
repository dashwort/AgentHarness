using System.Text.Json.Serialization;
using System.Text.Json;

namespace AgentHarness.Core.Domain;

/// <summary>A tool name and its JSON arguments.</summary>
public record Call(string Name, string Arguments = "{}")
{
    /// <summary>Gets the optional provider identity used to replay a tool result.</summary>
    [JsonIgnore]
    public string? ProviderCallId
    {
        get; init;
    }

    /// <summary>Checks that the arguments are a JSON object.</summary>
    public bool Valid()
    {
        try
        {
            using var document = JsonDocument.Parse(Arguments);

            var valid = document.RootElement.ValueKind == JsonValueKind.Object;

            return valid;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Reads an optional argument as text.</summary>
    public string? Get(string key)
    {
        using var document = JsonDocument.Parse(Arguments);

        if (!document.RootElement.TryGetProperty(key, out var property))
        {
            return null;
        }

        var value = property.ToString();

        return value;
    }

    /// <summary>Reads a required argument as text.</summary>
    public string Require(string key)
    {
        var value = Get(key) ?? throw new ArgumentException($"Missing {key}");

        return value;
    }
}
