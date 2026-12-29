namespace AgentHarness.Domain;

/// <summary>Machine-readable result of a tool invocation.</summary>
public enum ToolResultCode
{
    /// <summary>The operation succeeded.</summary>
    Success,
    /// <summary>The requested operation was denied.</summary>
    Denied,
    /// <summary>Execution exceeded its deadline.</summary>
    Timeout,
    /// <summary>The operation failed.</summary>
    Failure,
    /// <summary>Arguments did not satisfy the contract.</summary>
    InvalidArguments,
    /// <summary>Execution stopped before the effect could be observed.</summary>
    Unknown
}
