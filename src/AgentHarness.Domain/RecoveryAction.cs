namespace AgentHarness.Domain;

/// <summary>Decisions available to the operator of a stopped run.</summary>
public enum RecoveryAction
{
    /// <summary>Increase exhausted budgets.</summary>
    Extend,
    /// <summary>Remove a resolved blocker.</summary>
    Unblock,
    /// <summary>Record the observed outcome of an interrupted action.</summary>
    Reconcile,
    /// <summary>Allow a fresh attempt at an interrupted inspection.</summary>
    Retry,
    /// <summary>Restore the committed private task snapshot without resolving an action.</summary>
    Repair,
    /// <summary>Close the session permanently.</summary>
    Abandon
}
