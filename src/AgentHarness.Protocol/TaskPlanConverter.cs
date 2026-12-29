using System.Text.Json;
using System.Text.Json.Serialization;

using AgentHarness.Domain;

namespace AgentHarness.Protocol;

/// <summary>Validates checklist state when decoding a checkpoint.</summary>
public sealed class TaskPlanConverter : JsonConverter<TaskPlan>
{
    /// <inheritdoc/>
    public override TaskPlan Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);

        try
        {
            var plan = Decode(document.RootElement);

            return plan;
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or ArgumentException)
        {
            throw new JsonException("Invalid saved checklist. Start a fresh run.", error);
        }
    }

    private static TaskPlan Decode(JsonElement root)
    {
        var fields = root.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);

        string[] items = fields["items"].Deserialize<string[]>() ?? throw new JsonException();

        if (!fields["cursor"].TryGetInt32(out int cursor))
        {
            throw new JsonException("Invalid checklist position. Start a fresh run.");
        }

        if (cursor < 0 || cursor > items.Length || items.Any(string.IsNullOrWhiteSpace))
        {
            throw new JsonException("Invalid saved checklist. Start a fresh run.");
        }

        var plan = new TaskPlan(items, cursor, fields["recovered"].GetBoolean(), fields["blocker"].GetString());

        return plan;
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, TaskPlan value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();

        writer.WritePropertyName("items");

        JsonSerializer.Serialize(writer, value.Items, options);

        writer.WriteNumber("cursor", value.Cursor);

        writer.WriteBoolean("recovered", value.Recovered);

        writer.WriteString("blocker", value.Blocker);

        writer.WriteEndObject();
    }
}
