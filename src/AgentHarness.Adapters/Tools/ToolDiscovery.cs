using AgentHarness.Domain;
using AgentHarness.Protocol;

namespace AgentHarness.Adapters.Tools;

internal static class ToolDiscovery
{
    internal static Tool Define(string name, string description, string fields, bool initial = false)
    {
        var parameters = fields.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var properties = parameters.ToDictionary(key => key.TrimEnd('?'), DefineProperty);

        var required = parameters.Where(p => !p.EndsWith('?')).ToArray();

        var schema = Wire.Encode(new
        {
            type = "object",
            properties,
            required
        });

        var toolDefinition = new Tool(name, description, schema, initial);

        return toolDefinition;
    }

    private static object DefineProperty(string key)
    {
        string type = "string";

        if (key.TrimEnd('?') is "offset" or "limit")
        {
            type = "integer";
        }

        var definePropertyResult = new
        {
            type
        };

        return definePropertyResult;
    }

    internal static Output SearchTools(Call call, IReadOnlyList<Tool> tools)
    {
        var candidates = tools.Where(t => !t.Initial && t.Registration.Purpose != ToolPurpose.Discover);

        var matches = Rank.Search(candidates,
            call.Require("query"), t => t.Name, t => t.Description).ToArray();

        var text = string.Join("\n", matches.Select(t => $"{t.Name} {t.Description} {t.Schema}"));

        var searchToolsResult = new Output(text)
        {
            Discovered = [.. matches.Select(tool => tool.Name)]
        };

        return searchToolsResult;
    }

    internal static Output SearchSkills(Call call, IReadOnlyList<Skill> skills)
    {
        var names = Rank.Search(skills, call.Require("query"), s => s.Name, s => s.Description);

        var text = string.Join("\n", names.Select(s => s.Name + " " + s.Description)
            .DefaultIfEmpty("No matching workflow."));

        var skillResults = new Output(text);

        return skillResults;
    }
}
