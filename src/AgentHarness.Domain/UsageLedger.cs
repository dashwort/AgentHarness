namespace AgentHarness.Domain;

internal static class UsageLedger
{
    internal static State Reserve(State state, Metrics usage)
    {
        if (state.ReservationBase != null || usage.ModelCalls != state.Metrics.ModelCalls + 1)
        {
            throw new InvalidOperationException("An attempt may reserve only once.");
        }

        Validate(state.Metrics, usage);

        var next = state with
        {
            ReservationBase = state.Metrics,
            Metrics = usage
        };

        return next;
    }

    internal static State Commit(State state, Metrics usage)
    {
        var floor = state.ReservationBase ?? throw new InvalidOperationException("No attempt to settle.");

        Validate(floor, usage);

        if (usage.ModelCalls != state.Metrics.ModelCalls || usage.Turns != state.Metrics.Turns)
        {
            throw new InvalidOperationException("Settlement must match the reserved attempt.");
        }

        var next = state with
        {
            ReservationBase = null,
            Metrics = usage
        };

        return next;
    }

    private static void Validate(Metrics previous, Metrics current)
    {
        bool tokens = current.InputTokens < previous.InputTokens || current.OutputTokens < previous.OutputTokens;

        bool work = current.Actions != previous.Actions || current.ToolErrors != previous.ToolErrors || current.Denials != previous.Denials;

        bool charges = current.Turns < previous.Turns || (current.Cost ?? 0) < (previous.Cost ?? 0);

        bool attempts = current.ModelErrors < previous.ModelErrors || current.Retries < previous.Retries;

        bool estimates = current.EstimatedAttempts < previous.EstimatedAttempts || current.UncertainAttempts < previous.UncertainAttempts;

        bool counters = current.ExternalTicks < previous.ExternalTicks || attempts || estimates;

        if (tokens || work || charges)
        {
            throw new InvalidOperationException("Usage cannot rewind the session.");
        }

        if (counters || current.PeakContext < previous.PeakContext || current.Compactions < previous.Compactions)
        {
            throw new InvalidOperationException("Incomplete usage report.");
        }
    }
}
