namespace AgentHarness.Domain;

/// <summary>Describes the potential effect on workspace evidence.</summary>
public enum ToolEffect
{
    /// <summary>May affect any resource.</summary>
    Unknown,
    /// <summary>Reads without changing resources.</summary>
    Inspect,
    /// <summary>Modifies a workspace resource.</summary>
    Write,
    /// <summary>Executes a host command.</summary>
    Command,
    /// <summary>Changes only internal session state.</summary>
    Control,
    /// <summary>Modifies private task files outside the project.</summary>
    PrivateWrite
}
