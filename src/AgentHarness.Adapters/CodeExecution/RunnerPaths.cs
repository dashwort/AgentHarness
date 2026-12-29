namespace AgentHarness.Adapters.CodeExecution;

/// <summary>Resolves executable paths once when the run's permissions are bound.</summary>
internal sealed class RunnerPaths
{
    internal RunnerPaths(bool shell, string? executablePath)
    {
        string path = executablePath ?? Environment.GetEnvironmentVariable("PATH") ?? "";

        if (shell)
        {
            Shell = Resolve("pwsh", path);

            if (!OperatingSystem.IsWindows())
            {
                Shell = Executable("/bin/sh");
            }
        }

    }

    internal string? Shell
    {
        get;
    }

    internal string Identity => Shell ?? "none";

    private static string? Resolve(string program, string path)
    {
        if (OperatingSystem.IsWindows())
        {
            program += ".exe";
        }

        foreach (string entry in path.Split(Path.PathSeparator))
        {
            string folder = entry.Trim('"');

            if (!Path.IsPathFullyQualified(folder))
            {
                continue;
            }

            string? resolved = Executable(Path.Combine(folder, program));

            if (resolved != null)
            {
                return resolved;
            }
        }

        return null;
    }

    private static string? Executable(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

            if ((File.GetUnixFileMode(path) & execute) == 0)
            {
                return null;
            }
        }

        string absolute = Path.GetFullPath(path);

        return absolute;
    }
}
