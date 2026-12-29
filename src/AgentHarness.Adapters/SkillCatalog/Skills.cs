using System.Text.RegularExpressions;
using System.Text;
using AgentHarness.Adapters.Security;
using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Adapters.SkillCatalog;

/// <summary>Discovers and loads skills from configured directories.</summary>
public sealed class Skills : ISkillCatalog
{
    /// <summary>Gets the discovered skills.</summary>
    public IReadOnlyList<Skill> SkillsList
    {
        get;
    }

    IReadOnlyList<Skill> ISkillCatalog.Skills => SkillsList;

    /// <summary>Discovers valid skill directories under the supplied roots.</summary>

    public Skills(IEnumerable<string> roots)
    {
        var found = new Dictionary<string, Skill>(StringComparer.OrdinalIgnoreCase);

        Roots = roots.Select(Paths.CanonicalRoot).ToArray();

        foreach (var root in Roots.Where(Directory.Exists))
        {
            foreach (var directory in Paths.Entries(root, root).Where(Directory.Exists).Order())
            {
                var skill = ReadSkill(directory);

                if (skill != null)
                {
                    found[skill.Name] = skill;
                }
            }
        }

        SkillsList = found.Values.ToArray();
    }

    /// <summary>Gets the configured roots, including directories without installed skills.</summary>
    public IReadOnlyList<string> Roots
    {
        get;
    }

    private static Skill? ReadSkill(string directory)
    {
        var file = Paths.Inside(directory, "SKILL.md");

        if (!File.Exists(file))
        {
            return null;
        }

        using var reader = File.OpenText(file);

        if (reader.ReadLine()?.Trim() != "---")
        {
            return null;
        }

        var header = new StringBuilder();

        while (reader.ReadLine() is { } line && line.TrimEnd() != "---")
        {
            header.AppendLine(line);

            if (header.Length > 65536)
            {
                throw new InvalidDataException("Skill header too large.");
            }
        }

        var metadata = new YamlDotNet.Serialization.DeserializerBuilder().Build()
            .Deserialize<Dictionary<string, object>>(header.ToString());

        var name = metadata?.GetValueOrDefault("name") as string;

        var description = metadata?.GetValueOrDefault("description") as string;

        if (name == null || string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        bool validName = Regex.IsMatch(name, "^[a-z0-9-]{1,64}$");

        if (!validName || Path.GetFileName(directory) != name)
        {
            return null;
        }

        var skill = new Skill(name, description, directory);

        return skill;
    }

    /// <summary>Loads the skill document or a resource within its directory.</summary>

    public async ValueTask<string> LoadAsync(string name, string? resource, CancellationToken token)
    {
        var skill = SkillsList.SingleOrDefault(s => s.Name == name)
            ?? throw new ArgumentException($"Unknown skill. Use {BuiltinToolNames.SearchSkills} for workflow names or {BuiltinToolNames.SearchTools} for file operations.");

        var path = Paths.Inside(skill.Path, resource ?? "SKILL.md");

        var content = await File.ReadAllTextAsync(path, token);

        return content;
    }
}
