using System.Collections.Immutable;
using AgentHarness.Adapters.Security;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;

namespace AgentHarness.Adapters.CodeExecution;

/// <summary>The exact host process submitted for one decision and launch.</summary>
public sealed class HostCommand
{
    private readonly DateTime _created;

    /// <summary>Gets the absolute working directory.</summary>
    public string Folder
    {
        get;
    }

    /// <summary>Gets the resolved shell executable.</summary>
    public string Shell
    {
        get;
    }

    /// <summary>Gets the arguments passed directly to the shell.</summary>
    public ImmutableArray<string> Arguments
    {
        get;
    }

    /// <summary>Gets the runtime-generated prompt for this invocation.</summary>
    public Call Review
    {
        get;
    }

    /// <summary>Time allowed after approval, subject to the overall run deadline.</summary>
    public int TimeoutSeconds
    {
        get;
    }

    internal Action<string>? Progress
    {
        get;
    }

    internal HostCommand(string root, string command, string shell, int seconds, Action<string>? progress)
    {
        TimeoutSeconds = seconds;

        Progress = progress;

        Folder = Paths.CanonicalRoot(root);

        _created = Directory.GetCreationTimeUtc(Folder);

        Shell = shell;

        Arguments = ["-c", command];

        if (OperatingSystem.IsWindows())
        {
            Arguments = ["-NoProfile", "-Command", command];
        }

        Review = new(BuiltinToolNames.RunCommand, Wire.Encode(new
        {
            invocation = Guid.NewGuid(),
            folder = Folder,
            shell = Shell,
            arguments = Arguments.RemoveAt(Arguments.Length - 1),
            timeoutSeconds = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            command
        }));
    }

    internal bool Current()
    {
        bool sameFolder = Directory.Exists(Folder) && Paths.CanonicalRoot(Folder) == Folder &&
            Directory.GetCreationTimeUtc(Folder) == _created;

        bool valid = sameFolder && File.Exists(Shell);

        return valid;
    }

    internal static ValueTask<Output> RunAsync(HostCommand request, CancellationToken token)
    {
        var result = Processes.Run(request.Folder, request.Shell, request.Arguments, request.TimeoutSeconds, token, progress: request.Progress);

        return result;
    }

    /// <summary>Displays the entire request with control characters escaped.</summary>
    public static string Preview(Call review)
    {
        string message = "The command, scripts and child processes run with your host permissions. " +
            "They can access files outside the project and use the network.\n" +
            "Folder: " + Wire.Encode(review.Require("folder")) + "\n" +
            "Shell: " + Wire.Encode(review.Require("shell")) + " " + review.Require("arguments") + "\n" +
            "Timeout: " + review.Require("timeoutSeconds") + " seconds or remaining run time, whichever is shorter.\n" +
            "Command: " + Wire.Encode(review.Require("command"));

        return message;
    }
}
