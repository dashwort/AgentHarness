using AgentHarness.Domain;
using System.Text.Json;

namespace AgentHarness.Adapters.Tools;

internal record ToolSpec(string Name, string Description, string Fields, ToolAccess Access, bool Initial,
    Func<Toolbox, Call, CancellationToken, ValueTask<Output>> Invoke)
{
    internal bool Accepts(Call call)
    {
        using var document = JsonDocument.Parse(call.Arguments);

        foreach (string field in Fields.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string key = field.TrimEnd('?');

            if (!document.RootElement.TryGetProperty(key, out var value))
            {
                if (field.EndsWith('?'))
                {
                    continue;
                }

                return false;
            }

            if (!ValidField(key, value))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ValidField(string key, JsonElement value)
    {
        if (key is "offset" or "limit")
        {
            bool integer = value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _);

            return integer;
        }

        bool text = value.ValueKind == JsonValueKind.String;

        return text;
    }
}
