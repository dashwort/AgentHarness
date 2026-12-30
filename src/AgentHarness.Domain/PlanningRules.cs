namespace AgentHarness.Domain;

/// <summary>Defines how checklist progress is recorded.</summary>
public static class PlanningRules
{
    /// <summary>Whether matching successful operations advance the checklist.</summary>
    public static bool TracksOperations(this PlanningMode mode)
    {
        bool automatic = mode is PlanningMode.BeforeWork or PlanningMode.Optional;

        return automatic;
    }
}
