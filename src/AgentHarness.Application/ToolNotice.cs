using AgentHarness.Domain;

namespace AgentHarness.Application;

internal static class ToolNotice
{
    internal static string Describe(State state, Call call, Output? output)
    {
        var evidence = state.Evidence.LastOrDefault();

        var effect = state.PendingOperation?.Effect ?? evidence?.Effect;

        var resource = evidence?.Resource;

        if (state.PendingOperation != null)
        {
            resource = state.PendingOperation.Resource;
        }

        string target = Target(call, effect, resource);

        if (output == null)
        {
            return target;
        }

        if (output.Denied)
        {
            string denied = $"Blocked {target}: {Denial(output)}";

            return denied;
        }

        if (output.TimedOut)
        {
            string timeout = "Timed out " + target;

            return timeout;
        }

        if (output.Failed)
        {
            string failure = $"Failed {target}";

            return failure;
        }

        string label = "Finished " + target;

        if (effect == ToolEffect.Write)
        {
            label = "Saved " + target;
        }

        return label;
    }

    private static string Denial(Output output)
    {
        return "permission denied or tool unavailable";
    }

    private static string Target(Call call, ToolEffect? effect, string? resource)
    {
        if (effect == ToolEffect.Command || resource == null || !SafePath(resource))
        {
            return call.Name;
        }

        if (effect == ToolEffect.Write)
        {
            return resource;
        }

        var target = call.Name + " " + resource;

        return target;
    }

    private static bool SafePath(string path)
    {
        bool safe = path.Length is > 0 and <= 140 && path.All(c => char.IsLetterOrDigit(c) || " ./_-".Contains(c));

        return safe;
    }
}
