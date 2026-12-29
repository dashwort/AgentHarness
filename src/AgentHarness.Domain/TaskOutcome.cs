namespace AgentHarness.Domain;

/// <summary>Describes what the runtime can establish about the result.</summary>
public enum TaskOutcome
{
    /// <summary>A conversation ended without external actions.</summary>
    Answered,
    /// <summary>All required checks have fresh evidence.</summary>
    Verified,
    /// <summary>The runtime lacks independent proof of the work.</summary>
    Unverified,
    /// <summary>Some requirements remain outstanding.</summary>
    Partial,
    /// <summary>The run requires a user decision.</summary>
    Blocked,
    /// <summary>Execution or verification failed.</summary>
    Failed
}
