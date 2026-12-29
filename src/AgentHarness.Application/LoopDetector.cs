using AgentHarness.Ports.Outbound;
using AgentHarness.Domain;

namespace AgentHarness.Application;

internal sealed class LoopDetector(SessionCheckpoint session, IModelProtocol protocol)
{
    internal bool IsRepeatedCycle(Call call, string action, int count)
    {
        bool read = IsWorkspaceRead(call.Name);

        // A failed read may need a retry. Use the ordinary repeat cap for failures.
        var previous = session.Current.History;

        bool capped = count > session.Limits.Repeats;

        var prior = previous.LastOrDefault()?.Receipt;

        bool successfulRead = read && prior?.Name == call.Name && prior.Code == ToolResultCode.Success;

        if (capped && !successfulRead)
        {
            return true;
        }

        if (read)
        {
            return false;
        }

        // Retain the existing bound for alternating non-read actions.
        var history = session.Current.History;

        if (history.Length < 8)
        {
            return false;
        }

        var matches = history[^4].Text == action && history[^2].Text != action;

        var repeated = history.TakeLast(8).Take(4).SequenceEqual(history.TakeLast(4));

        var cycle = matches && repeated;

        return cycle;
    }

    internal static bool IsWorkspaceRead(string name)
    {
        bool read = name is BuiltinToolNames.ReadFile or BuiltinToolNames.SearchContent or BuiltinToolNames.ListDirectory;

        return read;
    }

    internal bool RepeatedReads(Call[] calls)
    {
        var history = session.Current.History;

        int attempts = Math.Max(2, session.Limits.Repeats);

        var actions = calls.Select(protocol.Encode).ToArray();

        int maximum = Math.Min(16, history.Length / 2 / attempts);

        for (int width = calls.Length; width <= maximum; width++)
        {
            int size = width * 2;

            if (history[^size].Text != actions[0])
            {
                continue;
            }

            var cycle = history.AsSpan(history.Length - size, size);

            if (MatchesReads(cycle, actions) && IdenticalCycles(size, attempts))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesReads(ReadOnlySpan<Message> cycle, string[] actions)
    {
        for (int index = 0; index < cycle.Length; index += 2)
        {
            int position = index / 2;

            if (position < actions.Length && cycle[index].Text != actions[position])
            {
                return false;
            }

            var receipt = cycle[index + 1].Receipt;

            if (receipt?.Code != ToolResultCode.Success || !IsWorkspaceRead(receipt.Name))
            {
                return false;
            }
        }

        return true;
    }

    private bool IdenticalCycles(int size, int attempts)
    {
        var history = session.Current.History;

        var last = history.AsSpan(history.Length - size, size);

        for (int attempt = 2; attempt <= attempts; attempt++)
        {
            var earlier = history.AsSpan(history.Length - size * attempt, size);

            if (!last.SequenceEqual(earlier))
            {
                return false;
            }
        }

        return true;
    }
}
