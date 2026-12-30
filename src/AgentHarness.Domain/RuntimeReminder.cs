namespace AgentHarness.Domain;

/// <summary>Identifies predefined runtime guidance independently of model and tool text.</summary>
public enum RuntimeReminder
{
    /// <summary>No additional guidance.</summary>
    None,
    /// <summary>A successful inspection returned the same result.</summary>
    Unchanged,
    /// <summary>A mixed or dependent batch was split.</summary>
    Separate,
    /// <summary>A plan is required before replying.</summary>
    CreatePlan,
    /// <summary>The active plan step must be completed.</summary>
    CompleteStep,
    /// <summary>The active operation needs a successful result.</summary>
    PerformStep
}
