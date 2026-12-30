namespace AgentHarness.Domain;

/// <summary>Explicit operator decision and additional cumulative budget for a stopped run.</summary>
public sealed record RecoveryDecision(RecoveryAction Action, string Explanation = "",
    int Turns = 0, int Actions = 0, int Tokens = 0, decimal Cost = 0)
{
    /// <summary>The revision inspected by the operator.</summary>
    public long? ExpectedRevision
    {
        get; init;
    }

    /// <summary>Pending operation reviewed by the operator.</summary>
    public string? OperationId
    {
        get; init;
    }

    /// <summary>Stable unique identity for idempotent resubmission.</summary>
    public string? DecisionId
    {
        get; init;
    }

    /// <summary>Binds this decision to a previously inspected snapshot.</summary>
    public RecoveryDecision For(State inspected, string id)
    {
        var decision = this with
        {
            ExpectedRevision = inspected.Revision,
            OperationId = inspected.PendingOperation?.Id,
            DecisionId = id
        };

        return decision;
    }
}
