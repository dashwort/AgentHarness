using System.Text.Json.Serialization;
using System.Text.Json;
using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Application;

/// <summary>Serializes and parses the shared JSON wire format.</summary>
public static class Wire
{
    /// <summary>Options used by the shared wire format.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Serializes a value using the wire format.</summary>
    public static string Encode<T>(T value)
    {
        var encoded = JsonSerializer.Serialize(value, Json);

        return encoded;
    }

    /// <summary>Parses a tool call from model text when possible.</summary>
    public static Call? ParseCall(string text)
    {
        text = text.Trim();

        if (text.StartsWith("```") && text.Contains('\n'))
        {
            text = text[(text.IndexOf('\n') + 1)..].TrimEnd('`').Trim();
        }

        if (!text.StartsWith('{'))
        {
            return null;
        }

        try
        {
            var call = ParseObject(text);

            return call;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Call? ParseObject(string text)
    {
        using var document = JsonDocument.Parse(text);

        var root = document.RootElement;

        if (!root.TryGetProperty("arguments", out var args) || args.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!root.TryGetProperty("name", out var name) && !root.TryGetProperty("tool", out name))
        {
            return null;
        }

        if (name.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var call = new Call(name.GetString()!, args.GetRawText());

        return call;
    }
}
