namespace AgentHarness.Domain;

/// <summary>Exclusive dispositions of a tool request.</summary>
public enum OutputKind
{
    /// <summary>Action completed.</summary>
    Success,
    /// <summary>Known failure.</summary>
    Failure,
    /// <summary>Malformed request.</summary>
    Invalid,
    /// <summary>Malformed request for a restricted resource.</summary>
    Restricted,
    /// <summary>Rejected by policy.</summary>
    Denied,
    /// <summary>Rejected by the operator.</summary>
    Refused,
    /// <summary>Unknown effects require reconciliation.</summary>
    Uncertain
}
