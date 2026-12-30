using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.Json;
using AgentHarness.Domain;

namespace AgentHarness.Protocol;

/// <summary>Serializes and parses the shared JSON wire format.</summary>
public static class Wire
{
    /// <summary>Options used by the shared wire format.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { ConfigureIdentity } },
        Converters = { new JsonStringEnumConverter(), new TaskPlanConverter() }
    };

    /// <summary>Preserves provider identities in private storage while excluding them from semantic comparisons.</summary>
    public static readonly JsonSerializerOptions Checkpoints = new(Json)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    private static void ConfigureIdentity(JsonTypeInfo type)
    {
        if (type.Type == typeof(Tool))
        {
            var metadata = type.Properties.Single(property => property.Name == "registration");

            metadata.ShouldSerialize = (_, _) => false;
        }

        if (type.Type == typeof(Call))
        {
            var identity = type.Properties.Single(property => property.Name == "providerCallId");

            identity.ShouldSerialize = (_, _) => false;
        }

        if (type.Type == typeof(Message))
        {
            // Assistant text already encodes the call. Only checkpoints need the typed copy.
            var invocation = type.Properties.Single(property => property.Name == "invocation");

            invocation.ShouldSerialize = (_, _) => false;

            var receipt = type.Properties.Single(property => property.Name == "receipt");

            receipt.ShouldSerialize = (_, value) => value != null;
        }
    }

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
