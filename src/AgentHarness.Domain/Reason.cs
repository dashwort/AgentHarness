namespace AgentHarness.Domain;

/// <summary>The reason an agent session stopped.</summary>
public enum Reason
{
    /// <summary>The objective was completed.</summary>
    Completed,
    /// <summary>The caller cancelled the session.</summary>
    Cancelled,
    /// <summary>The time limit was reached.</summary>
    TimeLimit,
    /// <summary>The turn limit was reached.</summary>
    TurnLimit,
    /// <summary>The action limit was reached.</summary>
    ActionLimit,
    /// <summary>The token limit was reached.</summary>
    TokenLimit,
    /// <summary>The cost limit was reached or pricing was unavailable.</summary>
    CostLimit,
    /// <summary>An action or cycle repeated too often.</summary>
    RepeatedAction,
    /// <summary>A pending action has an unknown outcome.</summary>
    AmbiguousAction,
    /// <summary>The model failed or returned no answer.</summary>
    ModelError,
    /// <summary>The context budget was exhausted.</summary>
    ContextLimit,
    /// <summary>The model or permission policy changed.</summary>
    ConfigurationChanged,
    /// <summary>Required plan work is blocked or unfinished.</summary>
    PlanBlocked,
    /// <summary>A required action was denied.</summary>
    ActionDenied,
    /// <summary>The operator permanently closed this run.</summary>
    Abandoned,
    /// <summary>The model stopped mid-response at its output limit.</summary>
    OutputLimit,
    /// <summary>The provider refused the request.</summary>
    ModelRefusal,
    /// <summary>The provider reported an incomplete answer.</summary>
    ModelInterrupted,
    /// <summary>Another session holds an overlapping project lease. Retry without replaying an effect.</summary>
    WorkspaceBusy
}
