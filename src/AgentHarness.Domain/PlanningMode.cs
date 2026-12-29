namespace AgentHarness.Domain;

/// <summary>Controls when a persistent checklist is needed.</summary>
public enum PlanningMode
{
    /// <summary>Run without a checklist.</summary>
    None,

    /// <summary>Permit a direct conversational response before any action.</summary>
    BeforeWork,

    /// <summary>Require a checklist even for a direct response.</summary>
    Required
}
