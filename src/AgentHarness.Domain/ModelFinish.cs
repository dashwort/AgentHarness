namespace AgentHarness.Domain;

/// <summary>Provider termination independent of response text and transport framing.</summary>
public enum ModelFinish
{
    /// <summary>The provider returned a complete answer.</summary>
    Stop,
    /// <summary>The provider returned complete calls.</summary>
    ToolCalls,
    /// <summary>A length budget stopped generation.</summary>
    Length,
    /// <summary>The provider declined the request.</summary>
    Refusal,
    /// <summary>The provider ended without confirming a complete response.</summary>
    Interrupted,
    /// <summary>A provider requests one separately budgeted text protocol fallback.</summary>
    TextFallback
}
