namespace AgentHarness.Domain;

/// <summary>Assesses required checks using only observations from this session.</summary>
public static class CompletionEvaluator
{
    /// <summary>Classifies execution separately from the reason the loop stopped.</summary>
    public static TaskOutcome Evaluate(State state, Reason stop)
    {
        bool blocked = stop is Reason.ActionDenied or Reason.AmbiguousAction or Reason.PlanBlocked;

        if (blocked || stop == Reason.ConfigurationChanged || state.Pending != null)
        {
            return TaskOutcome.Blocked;
        }

        if (stop == Reason.ModelError)
        {
            return TaskOutcome.Failed;
        }

        if (stop != Reason.Completed)
        {
            return TaskOutcome.Partial;
        }

        if (state.Metrics.Denials > state.AcknowledgedDenials)
        {
            return TaskOutcome.Blocked;
        }

        if (state.Request.Requirements.IsEmpty)
        {
            var result = WithoutRequirements(state);

            return result;
        }

        var outcome = AssessChecks(state);

        return outcome;
    }

    private static TaskOutcome WithoutRequirements(State state)
    {
        bool acted = state.Evidence.Any(item => item.Effect != ToolEffect.Control);

        var outcome = acted ? TaskOutcome.Unverified : TaskOutcome.Answered;

        return outcome;
    }

    /// <summary>Lists checks without fresh successful evidence.</summary>
    public static IEnumerable<VerificationRequirement> Outstanding(State state)
    {
        foreach (var check in state.Request.Requirements)
        {
            if (!Passed(Observation(state, check)))
            {
                yield return check;
            }
        }
    }

    private static TaskOutcome AssessChecks(State state)
    {
        foreach (var check in Outstanding(state))
        {
            var observation = Observation(state, check);

            if (observation?.Result == ToolResultCode.Denied)
            {
                return TaskOutcome.Blocked;
            }

            if (observation != null)
            {
                return TaskOutcome.Failed;
            }
        }

        bool incomplete = Outstanding(state).Any();

        var outcome = incomplete ? TaskOutcome.Partial : TaskOutcome.Verified;

        return outcome;
    }

    private static bool Passed(Evidence? observation)
    {
        bool passed = observation is { Result: ToolResultCode.Success, ExitCode: 0 };

        return passed;
    }

    private static Evidence? Observation(State state, VerificationRequirement check)
    {
        foreach (var item in state.Evidence.Skip(state.EvidenceStart).Reverse())
        {
            if (item.Effect == ToolEffect.Command && item.Capability == nameof(ToolPurpose.Execute) && item.Resource == check.Command)
            {
                return item;
            }

            if (Invalidates(state, item))
            {
                break;
            }
        }

        return null;
    }

    private static bool Invalidates(State state, Evidence item)
    {
        if (item.Result == ToolResultCode.Denied)
        {
            return false;
        }

        if (item.Effect == ToolEffect.Command)
        {
            bool trusted = item.Capability == nameof(ToolPurpose.Execute);

            bool untracked = !trusted || !state.Request.Requirements.Any(check => check.Command == item.Resource);

            return untracked;
        }

        bool mutating = item.Effect is ToolEffect.Write or ToolEffect.Unknown;

        return mutating;
    }
}
