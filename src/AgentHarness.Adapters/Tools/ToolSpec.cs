using AgentHarness.Domain;
using AgentHarness.Adapters.Security;
using System.Text.Json;

namespace AgentHarness.Adapters.Tools;

internal record ToolSpec(string Name, string Description, string Fields, ToolAccess Access, bool Initial,
    Func<Toolbox, Call, CancellationToken, ValueTask<Output>> Invoke)
{
    internal ToolRegistration Bind(Policy policy)
    {
        var approval = Access switch
        {
            ToolAccess.Command when policy.Trusted => ToolApproval.Host,
            ToolAccess.Command => ToolApproval.ReviewCommand,
            ToolAccess.Write when policy.Settings.ReviewFiles => ToolApproval.ReviewFile,
            _ => ToolApproval.Policy
        };

        var registration = Name switch
        {
            BuiltinToolNames.ReadFile => new ToolRegistration("path", true, true, ToolPurpose.Read, approval),
            BuiltinToolNames.ListDirectory => new("path", false, true, ToolPurpose.List, approval),
            BuiltinToolNames.SearchContent => new("path", false, true, ToolPurpose.Search, approval),
            BuiltinToolNames.WriteFile => new("path", false, true, ToolPurpose.Create, approval),
            BuiltinToolNames.EditFile => new("path", false, true, ToolPurpose.Edit, approval),
            BuiltinToolNames.RunCommand => new("command", Purpose: ToolPurpose.Execute, Approval: approval),
            BuiltinToolNames.SearchTools => new(Purpose: ToolPurpose.Discover, Approval: approval),
            BuiltinToolNames.GetOutput => new("id", Purpose: ToolPurpose.ReadOutput, Approval: approval),
            _ => new(Approval: approval)
        };

        return registration;
    }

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
