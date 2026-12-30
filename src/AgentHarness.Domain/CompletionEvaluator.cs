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
        bool inspected = OnlySuccessfulInspections(state);

        var outcome = inspected ? TaskOutcome.Answered : TaskOutcome.Unverified;

        return outcome;
    }

    /// <summary>Whether the entire session contains only successful reads or internal controls.</summary>
    public static bool OnlySuccessfulInspections(State state)
    {
        bool safe = state.Evidence.All(IsSuccessfulInspection);

        return safe;
    }

    private static bool IsSuccessfulInspection(Evidence item)
    {
        bool read = item.Effect is ToolEffect.Inspect or ToolEffect.Control;

        bool allowed = read && item.Result == ToolResultCode.Success;

        return allowed;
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

    /// <summary>Requests a final read only for a candidate verification.</summary>
    public static bool NeedsFinalObservation(State state)
    {
        bool eligible = !state.Request.Requirements.IsEmpty && state.Metrics.Denials <= state.AcknowledgedDenials;

        bool ready = eligible && !Outstanding(state).Any();

        return ready;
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

            if (observation != null && !Succeeded(observation))
            {
                return TaskOutcome.Failed;
            }
        }

        bool incomplete = Outstanding(state).Any() || state.FinalWorkspace == null;

        var outcome = incomplete ? TaskOutcome.Partial : TaskOutcome.Verified;

        return outcome;
    }

    private static bool Passed(Evidence? observation)
    {
        bool passed = Succeeded(observation) && observation?.Before?.Matches(observation.After) == true;

        return passed;
    }

    private static bool Succeeded(Evidence? observation)
    {
        bool passed = observation is { Result: ToolResultCode.Success, ExitCode: 0 };

        return passed;
    }

    private static Evidence? Observation(State state, VerificationRequirement check)
    {
        var expected = state.FinalWorkspace;

        bool fresh = state.Stop != Reason.Completed || expected != null;

        for (int index = state.Evidence.Length - 1; index >= state.EvidenceStart; index--)
        {
            var item = state.Evidence[index];

            if (Invalidates(state, item))
            {
                break;
            }

            if (item.Effect != ToolEffect.Command || item.Capability != nameof(ToolPurpose.Execute))
            {
                continue;
            }

            if (item.Resource == check.Command && !Succeeded(item))
            {
                return item;
            }

            expected ??= item.After;

            if (expected == null || !expected.Matches(item.Before) || !expected.Matches(item.After))
            {
                fresh = false;
            }

            if (item.Resource == check.Command && !fresh)
            {
                return null;
            }

            if (item.Resource == check.Command)
            {
                return item;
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
