using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using System.Text.Json;

namespace AgentHarness.Protocol;

/// <summary>Uses the shared JSON representation for model inputs and tool calls.</summary>
public sealed class JsonModelProtocol : IModelProtocol
{
    /// <inheritdoc/>
    public string Encode<T>(T value)
    {
        var encoded = Wire.Encode(value);

        return encoded;
    }

    /// <inheritdoc/>
    public string ActionKey(Call call)
    {
        try
        {
            using var document = JsonDocument.Parse(call.Arguments);

            using var stream = new MemoryStream();

            using (var writer = new Utf8JsonWriter(stream))
            {
                WriteValue(writer, document.RootElement);
            }

            var key = Wire.Encode(call.Name) + System.Text.Encoding.UTF8.GetString(stream.ToArray());

            return key;
        }
        catch (JsonException)
        {
            var raw = Wire.Encode(call);

            return raw;
        }
    }

    private static void WriteValue(Utf8JsonWriter writer, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();

            foreach (var property in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                writer.WritePropertyName(property.Name);

                WriteValue(writer, property.Value);
            }

            writer.WriteEndObject();
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray();

            foreach (var item in value.EnumerateArray())
            {
                WriteValue(writer, item);
            }

            writer.WriteEndArray();
        }
        else
        {
            value.WriteTo(writer);
        }
    }

    /// <inheritdoc/>
    public Call? ParseCall(string text)
    {
        var call = Wire.ParseCall(text);

        return call;
    }

    /// <inheritdoc/>
    public bool Valid(Call call)
    {
        bool valid = call.Valid();

        return valid;
    }

    /// <inheritdoc/>
    public string? Get(Call call, string name)
    {
        var value = call.Get(name);

        return value;
    }

    /// <inheritdoc/>
    public string[] ReadList(Call call, string name)
    {
        using var json = JsonDocument.Parse(call.Arguments);

        var values = json.RootElement.GetProperty(name).EnumerateArray().Select(x => x.GetString() ?? "").ToArray();

        return values;
    }
}
