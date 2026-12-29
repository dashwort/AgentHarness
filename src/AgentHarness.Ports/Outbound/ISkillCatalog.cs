using AgentHarness.Domain;

namespace AgentHarness.Ports.Outbound;

/// <summary>Lists and loads skills.</summary>
public interface ISkillCatalog
{
    /// <summary>Gets the directories that must be protected from workspace edits.</summary>
    IReadOnlyList<string> Roots
    {
        get;
    }

    /// <summary>The available skills.</summary>
    IReadOnlyList<Skill> Skills
    {
        get;
    }

    /// <summary>Loads the requested item.</summary>
    ValueTask<string> LoadAsync(string name, string? resource, CancellationToken token);
}
