using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentHarness.Core.Domain;

/// <summary>Reads legacy step objects at the storage boundary.</summary>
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

        if (fields.TryGetValue("steps", out var steps))
        {
            var migrated = Legacy(steps, fields);

            return migrated;
        }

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

    private static TaskPlan Legacy(JsonElement steps, Dictionary<string, JsonElement> fields)
    {
        List<string> done = [], remaining = [];

        string? blocker = null;

        foreach (var step in steps.EnumerateArray())
        {
            var data = step.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);

            string text = data["description"].GetString() ?? throw new JsonException();

            string status = data["status"].ToString().ToUpperInvariant();

            string[] known = ["PENDING", "ACTIVE", "COMPLETED", "BLOCKED"];

            if (!known.Contains(status))
            {
                throw new JsonException("Unknown checklist status. Start a fresh run.");
            }

            if (status == "BLOCKED")
            {
                blocker = "Blocked";

                if (fields.TryGetValue("note", out var note))
                {
                    blocker = note.ToString();
                }
            }

            var list = status == "COMPLETED" ? done : remaining;

            list.Add(text);
        }

        var plan = new TaskPlan([.. done, .. remaining], done.Count, Blocker: blocker);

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
