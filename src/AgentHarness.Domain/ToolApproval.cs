namespace AgentHarness.Domain;

/// <summary>Indicates which permission check is required for a registered operation.</summary>
public enum ToolApproval
{
    /// <summary>Requires explicit host trust.</summary>
    Host,
    /// <summary>Requires the registered capability and any resource checks.</summary>
    Policy,
    /// <summary>Requires approval of the exact file modification.</summary>
    ReviewFile,
    /// <summary>Requires approval of the exact host command.</summary>
    ReviewCommand
}
