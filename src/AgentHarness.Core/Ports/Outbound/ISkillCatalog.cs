using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Ports.Outbound;

/// <summary>Lists and loads skills.</summary>
public interface ISkillCatalog
{
    /// <summary>The available skills.</summary>
    IReadOnlyList<Skill> Skills
    {
        get;
    }

    /// <summary>Loads the requested item.</summary>
    ValueTask<string> LoadAsync(string name, string? resource, CancellationToken token);
}
