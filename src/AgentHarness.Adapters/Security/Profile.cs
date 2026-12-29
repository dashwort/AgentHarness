namespace AgentHarness.Adapters.Security;

/// <summary>Controls the runtime access level.</summary>
public enum Profile
{
    /// <summary>Read workspace files only.</summary>
    ReadOnly,
    /// <summary>Edit workspace files and request host commands.</summary>
    Project,
    /// <summary>Run host commands without approval.</summary>
    FullAccess
}
