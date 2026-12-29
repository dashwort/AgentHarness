using AgentHarness.Domain;
using System.Text.Json;

namespace AgentHarness.Protocol;

/// <summary>Reads the model's argument object at a protocol boundary.</summary>
public static class CallArguments
{
    /// <summary>Checks that the arguments are a JSON object.</summary>
    public static bool Valid(this Call call)
    {
        try
        {
            using var document = JsonDocument.Parse(call.Arguments);

            var valid = document.RootElement.ValueKind == JsonValueKind.Object;

            return valid;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Reads an optional argument as text.</summary>
    public static string? Get(this Call call, string key)
    {
        using var document = JsonDocument.Parse(call.Arguments);

        if (!document.RootElement.TryGetProperty(key, out var property))
        {
            return null;
        }

        var value = property.ToString();

        return value;
    }

    /// <summary>Reads a required argument as text.</summary>
    public static string Require(this Call call, string key)
    {
        var value = call.Get(key) ?? throw new ArgumentException($"Missing {key}");

        return value;
    }
}
