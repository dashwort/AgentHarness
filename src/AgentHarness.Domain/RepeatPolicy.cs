using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>Bounds repeating work using action keys and observations in the current execution scope.</summary>
public static class RepeatPolicy
{
    /// <summary>Counts consecutive requests for the same semantic action.</summary>
    public static int Count(State state, string key)
    {
        int count = 1;

        if (state.LastAction == key)
        {
            count += state.Repeated;
        }

        return count;
    }

    /// <summary>Detects repeated failures and alternating non-inspection cycles.</summary>
    public static bool Repeated(State state, string key, int count, bool inspection)
    {
        var records = state.Evidence;

        int limit = state.Request.Limits?.Repeats ?? new Limits().Repeats;

        var prior = records.LastOrDefault();

        bool observed = inspection && prior?.ActionKey == key && prior.Result == ToolResultCode.Success;

        if (count > limit && !observed)
        {
            return true;
        }

        if (inspection || records.Length - state.EvidenceStart < 4)
        {
            return false;
        }

        bool alternating = records[^2].ActionKey == key && records[^1].ActionKey != key;

        bool cycle = alternating && Identical(records, 2, 2);

        return cycle;
    }

    /// <summary>Matches the requested batch against unchanged observations, ignoring display text and event IDs.</summary>
    public static bool RepeatedReads(State state, string[] actions)
    {
        int attempts = Math.Max(1, state.Request.Limits?.Repeats ?? new Limits().Repeats);

        var records = state.Evidence;

        int maximum = Math.Min(16, (records.Length - state.EvidenceStart) / attempts);

        for (int width = actions.Length; width <= maximum; width++)
        {
            var cycle = records.AsSpan(records.Length - width, width);

            if (Matches(cycle, actions) && Identical(records, width, attempts))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Matches(ReadOnlySpan<Evidence> cycle, string[] actions)
    {
        for (int index = 0; index < cycle.Length; index++)
        {
            var item = cycle[index];

            if (index < actions.Length && item.ActionKey != actions[index])
            {
                return false;
            }

            if (item.Result != ToolResultCode.Success || item.Effect != ToolEffect.Inspect)
            {
                return false;
            }
        }

        return true;
    }

    private static bool Identical(ImmutableArray<Evidence> records, int width, int attempts)
    {
        var last = records.AsSpan(records.Length - width, width);

        for (int attempt = 2; attempt <= attempts; attempt++)
        {
            var earlier = records.AsSpan(records.Length - width * attempt, width);

            for (int index = 0; index < width; index++)
            {
                if (!SameObservation(last[index], earlier[index]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool SameObservation(Evidence left, Evidence right)
    {
        bool same = left.ActionKey == right.ActionKey && left.Result == right.Result && left.ExitCode == right.ExitCode;

        bool observed = left.ResultText == right.ResultText && left.Effect == right.Effect;

        bool matches = same && observed;

        return matches;
    }
}
