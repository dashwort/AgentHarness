namespace AgentHarness.Domain;

/// <summary>Describes a registered operation independently of its public name.</summary>
public enum ToolPurpose
{
    /// <summary>Unclassified host operation.</summary>
    Other,
    /// <summary>Enumerates a directory.</summary>
    List,
    /// <summary>Inspects content.</summary>
    Search,
    /// <summary>Reads a file page.</summary>
    Read,
    /// <summary>Creates a new file.</summary>
    Create,
    /// <summary>Changes an existing file.</summary>
    Edit,
    /// <summary>Executes the host's reviewed command.</summary>
    Execute,
    /// <summary>Finds enabled tools.</summary>
    Discover,
    /// <summary>Retrieves saved output.</summary>
    ReadOutput,
    /// <summary>Updates the internal plan.</summary>
    Plan
}
