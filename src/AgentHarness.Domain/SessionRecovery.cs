using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>Applies explicit recovery decisions without replaying uncertain effects.</summary>
public static class SessionRecovery
{
    internal static ImmutableArray<RecoveryAction> Allowed(State state)
    {
        if (state.Stop is Reason.Completed or Reason.Abandoned)
        {
            var none = ImmutableArray<RecoveryAction>.Empty;

            return none;
        }

        var actions = new List<RecoveryAction> { RecoveryAction.Abandon };

        if (state.ExtensionSnapshot != null)
        {
            actions.Add(RecoveryAction.Repair);
        }

        if (state.PendingOperation != null)
        {
            actions.Add(RecoveryAction.Reconcile);

            if (state.PendingOperation.Effect == ToolEffect.Inspect)
            {
                actions.Add(RecoveryAction.Retry);
            }
        }
        else if (state.Stop is Reason.PlanBlocked or Reason.ActionDenied)
        {
            actions.Add(RecoveryAction.Unblock);
        }
        else
        {
            actions.Add(RecoveryAction.Extend);
        }

        var choices = actions.ToImmutableArray();

        return choices;
    }

    /// <summary>Validates and records a single decision against the latest checkpoint.</summary>
    internal static State Apply(State state, RecoveryDecision decision, DateTimeOffset observedAt)
    {
        if (WasApplied(state, decision))
        {
            return state;
        }

        if (state.Stop is Reason.Completed or Reason.Abandoned)
        {
            throw new InvalidOperationException("This session is closed.");
        }

        ValidateTarget(state, decision);

        var effect = state.PendingOperation?.Effect ?? ToolEffect.Unknown;

        var request = Extend(state.Request, decision);

        var updated = decision.Action switch
        {
            RecoveryAction.Extend when request != state.Request => state,
            RecoveryAction.Unblock => Unblock(state, decision),
            RecoveryAction.Retry when effect == ToolEffect.Inspect => Resolve(state, "Retry inspection", observedAt, effect),
            RecoveryAction.Reconcile => Reconcile(state, decision, observedAt, effect),
            RecoveryAction.Repair when state.ExtensionSnapshot != null => state,
            RecoveryAction.Abandon => state with { Stop = Reason.Abandoned, Pending = null, PendingOperation = null, Outcome = TaskOutcome.Partial },
            _ => throw new InvalidOperationException("The recovery decision does not match this session.")
        };

        var result = updated with
        {
            Revision = checked(state.Revision + 1),
            Request = request,
            Recoveries = state.Recoveries.Add(decision)
        };

        return result;
    }

    /// <summary>Returns true for an exact duplicate. A reused decision ID with different content is an error.</summary>
    public static bool WasApplied(State state, RecoveryDecision decision)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(decision.DecisionId);

        var previous = state.Recoveries.FirstOrDefault(item => item.DecisionId == decision.DecisionId);

        if (previous != null && previous != decision)
        {
            throw new InvalidOperationException("Decision ID already used.");
        }

        bool duplicate = previous != null;

        return duplicate;
    }

    private static void ValidateTarget(State state, RecoveryDecision decision)
    {
        if (decision.ExpectedRevision != state.Revision || decision.OperationId != state.PendingOperation?.Id)
        {
            throw new InvalidOperationException("The session changed. Inspect its current revision and pending operation.");
        }

        if (state.Pending != null && state.PendingOperation == null)
        {
            throw new InvalidOperationException("Unidentified operation cannot be recovered.");
        }

        if (!state.AllowedRecovery.Contains(decision.Action))
        {
            throw new InvalidOperationException("Decision is not available for this checkpoint.");
        }

        if (decision.Action == RecoveryAction.Repair)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(decision.Explanation);
        }
    }

    private static Request Extend(Request request, RecoveryDecision decision)
    {
        bool negativeCount = decision.Turns < 0 || decision.Actions < 0 || decision.Tokens < 0;

        if (negativeCount || decision.Cost < 0)
        {
            throw new ArgumentException("Additional budgets must be positive.");
        }

        var limits = request.Limits ?? new();

        if (decision.Cost != 0 && limits.Cost == null)
        {
            throw new ArgumentException("The run has no cost ceiling to extend.");
        }

        var increased = limits with
        {
            Turns = checked(limits.Turns + decision.Turns),
            Actions = checked(limits.Actions + decision.Actions),
            Tokens = checked(limits.Tokens + decision.Tokens),
            Cost = limits.Cost + decision.Cost
        };

        if (limits == increased)
        {
            return request;
        }

        var updated = request with
        {
            Limits = increased
        };

        return updated;
    }

    private static State Unblock(State state, RecoveryDecision decision)
    {
        if (state.Pending != null || state.Stop is not (Reason.PlanBlocked or Reason.ActionDenied))
        {
            throw new InvalidOperationException("No resolved blocker to clear.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(decision.Explanation);

        var plan = state.Plan;

        if (plan != null)
        {
            plan = plan with
            {
                Blocker = null
            };
        }

        var updated = state with
        {
            Plan = plan,
            AcknowledgedDenials = state.Metrics.Denials,
            Stop = null,
            Answer = "",
            Unresolved = decision.Explanation,
            Repeated = 0,
            LastAction = null
        };

        return updated;
    }

    private static State Reconcile(State state, RecoveryDecision decision, DateTimeOffset at, ToolEffect effect)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(decision.Explanation);

        var updated = Resolve(state, "Operator report: " + decision.Explanation, at, effect);

        return updated;
    }

    private static State Resolve(State state, string resolution, DateTimeOffset at, ToolEffect effect)
    {
        var call = state.Pending ?? throw new InvalidOperationException("No interrupted action to resolve.");

        var metrics = state.Metrics with
        {
            Actions = checked(state.Metrics.Actions + 1)
        };

        var impact = effect == ToolEffect.Inspect ? ToolEffect.Inspect : ToolEffect.Unknown;

        var interrupted = new Evidence(metrics.Actions, call.Name, impact, null, ToolResultCode.Unknown, null, null, at)
        {
            OperationId = state.PendingOperation?.Id,
            Invocation = call,
            ProviderCallId = state.PendingOperation?.ProviderCallId,
            Resource = state.PendingOperation?.Resource,
            Capability = state.PendingOperation?.Capability ?? "Unknown",
            Revision = checked(state.Revision + 1)
        };

        var result = state with
        {
            Evidence = state.Evidence.Add(interrupted),
            Metrics = metrics,
            Pending = null,
            PendingOperation = null,
            PendingDetail = "",
            Stop = null,
            Repeated = 0,
            LastAction = null,
            Unresolved = call.Name + " - " + resolution
        };

        return result;
    }
}
