using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using System.Collections.Immutable;

namespace AgentHarness.Application;

internal static class ToolResources
{
    internal static string? Select(IModelProtocol protocol, Call call, Tool? tool)
    {
        if (tool?.Registration.ResourceField is not string field || !protocol.Valid(call))
        {
            return null;
        }

        var resource = protocol.Get(call, field);

        bool defaultsToRoot = tool.Registration.Purpose is ToolPurpose.List or ToolPurpose.Search;

        if (resource == null && defaultsToRoot)
        {
            return ".";
        }

        return resource;
    }

    internal static bool Independent(IModelProtocol protocol, Call[] calls, ImmutableArray<Tool> visible)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var call in calls)
        {
            var tool = visible.FirstOrDefault(candidate => candidate.Name == call.Name);

            if (tool?.Effect != ToolEffect.Inspect || !tool.Registration.IndependentRead)
            {
                return false;
            }

            var resource = Select(protocol, call, tool);

            if (string.IsNullOrWhiteSpace(resource) || Normalize(resource) is not string key || !seen.Add(key))
            {
                return false;
            }
        }

        return true;
    }

    private static string? Normalize(string resource)
    {
        var parts = new Stack<string>();

        foreach (var part in resource.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (!parts.TryPop(out _))
                {
                    return null;
                }

                continue;
            }

            parts.Push(part.Normalize());
        }

        var key = string.Join('/', parts.Reverse());

        return key;
    }
}
