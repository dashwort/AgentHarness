using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Application;

internal static class ToolNotice
{
    internal static string Describe(Call call, Output? output)
    {
        string target = Target(call);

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

        string label = call.Name switch
        {
            BuiltinToolNames.WriteFile or BuiltinToolNames.EditFile => "Saved " + target,
            _ => "Finished " + target
        };

        return label;
    }

    private static string Denial(Output output)
    {
        return "permission denied or tool unavailable";
    }

    private static string Target(Call call)
    {
        if (!call.Valid())
        {
            return call.Name;
        }

        string? path = call.Get("path");

        if (call.Name == BuiltinToolNames.RunCommand)
        {
            return call.Name;
        }

        if (path != null && SafePath(path))
        {
            string target = call.Name switch
            {
                BuiltinToolNames.WriteFile or BuiltinToolNames.EditFile => path,
                _ => call.Name + " " + path
            };

            return target;
        }

        return call.Name;
    }

    private static bool SafePath(string path)
    {
        bool safe = path.Length is > 0 and <= 140 && path.All(c => char.IsLetterOrDigit(c) || " ./_-".Contains(c));

        return safe;
    }
}

