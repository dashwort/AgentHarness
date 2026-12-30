namespace AgentHarness.Domain;

/// <summary>Controls when a persistent checklist is needed.</summary>
public enum PlanningMode
{
    /// <summary>Run without a checklist.</summary>
    None,

    /// <summary>Allow direct answers and inspections before planning changes.</summary>
    BeforeWork,

    /// <summary>Require a checklist even for a direct response.</summary>
    Required,

    /// <summary>Allow direct operations until a checklist is created.</summary>
    Optional
}
