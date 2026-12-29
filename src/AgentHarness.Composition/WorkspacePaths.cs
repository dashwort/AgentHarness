using AgentHarness.Adapters.Security;

namespace AgentHarness.Composition;

/// <summary>Validates the configured runtime directories before creating resources.</summary>
public static class WorkspacePaths
{
    /// <summary>Requires storage outside the workspace.</summary>
    public static void RequireSeparate(string root, string home) => Paths.RequireSeparate(root, home);

    /// <summary>Validates a project resource path.</summary>
    public static string Inside(string root, string relative)
    {
        var result = Paths.Inside(root, relative);

        return result;
    }
}
