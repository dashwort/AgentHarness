namespace AgentHarness.Domain;

/// <summary>Applies explicit recovery decisions without replaying uncertain effects.</summary>
public static class SessionRecovery
{
    /// <summary>Validates and records a single decision against the latest checkpoint.</summary>
    public static State Apply(State state, RecoveryDecision decision, ToolEffect effect, DateTimeOffset observedAt)
    {
        if (state.Stop is Reason.Completed or Reason.Abandoned)
        {
            throw new InvalidOperationException("This session is closed.");
        }

        var request = Extend(state.Request, decision);

        var updated = decision.Action switch
        {
            RecoveryAction.Extend when request != state.Request => state,
            RecoveryAction.Unblock => Unblock(state, decision),
            RecoveryAction.Retry when effect == ToolEffect.Inspect => Resolve(state, "Retry inspection", observedAt, effect),
            RecoveryAction.Reconcile => Reconcile(state, decision, observedAt, effect),
            RecoveryAction.Abandon => state with { Stop = Reason.Abandoned, Pending = null, Outcome = TaskOutcome.Partial },
            _ => throw new InvalidOperationException("The recovery decision does not match this session.")
        };

        var result = updated with
        {
            Request = request,
            Recoveries = state.Recoveries.Add(decision)
        };

        return result;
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

        var interrupted = new Evidence(metrics.Actions, call.Name, impact, null, ToolResultCode.Unknown, null, null, at);

        var result = state with
        {
            Evidence = state.Evidence.Add(interrupted),
            Metrics = metrics,
            Pending = null,
            Stop = null,
            Repeated = 0,
            LastAction = null,
            Unresolved = call.Name + " - " + resolution
        };

        return result;
    }
}
