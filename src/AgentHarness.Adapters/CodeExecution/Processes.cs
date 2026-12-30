using System.Diagnostics;
using System.Text;
using AgentHarness.Domain;

namespace AgentHarness.Adapters.CodeExecution;

/// <summary>Provides processes for the agent runtime.</summary>
public static class Processes
{
    /// <summary>Performs start.</summary>
    public static Process Start(string root, string program, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(program)
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        if (Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            // A child SDK must resolve its own targets when the host runs under MSBuild.
            string[] variables = ["MSBuildSDKsPath", "MSBUILD_EXE_PATH", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR",
                "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER", "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR"];

            foreach (string variable in variables)
            {
                info.Environment.Remove(variable);
            }
        }

        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        var startedProcess = Process.Start(info) ?? throw new IOException("Process start failed.");

        return startedProcess;
    }

    /// <summary>Performs kill.</summary>

    public static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static async Task<int> NextChunk(StreamReader reader, char[] chunk, CancellationToken token)
    {
        try
        {
            int count = await reader.ReadAsync(chunk, token);

            return count;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return 0;
        }
    }

    private static async Task<(string Text, bool Truncated)> Read(StreamReader reader, Action<string>? progress, CancellationToken token)
    {
        var result = new StringBuilder();

        var chunk = new char[4096];

        bool truncated = false;

        string tail = "";

        while (await NextChunk(reader, chunk, token) is int count && count > 0)
        {
            if (progress != null || result.Length + count > 1_000_000)
            {
                string recent = tail + new string(chunk, 0, count);

                tail = recent[Math.Max(0, recent.Length - 512)..];

                progress?.Invoke(tail);
            }

            int take = Math.Min(count, 1_000_000 - result.Length);

            result.Append(chunk, 0, take);

            if (take < count)
            {
                truncated = true;
            }
        }

        if (truncated)
        {
            result.Length -= tail.Length;

            result.Append(tail);
        }

        var capturedText = (result.ToString(), truncated);

        return capturedText;
    }

    /// <summary>Performs run.</summary>

    public static async ValueTask<Output> Run(string root, string program, IEnumerable<string> arguments, int seconds, CancellationToken caller, string? input = null, Action<string>? progress = null)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(caller);

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seconds);

        timer.CancelAfter(TimeSpan.FromSeconds(seconds));

        Process started;

        try
        {
            caller.ThrowIfCancellationRequested();

            started = Start(root, program, arguments);
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            Output startFailure = new(error.Message, OutputKind.Failure)
            {
                Stderr = error.Message
            };

            return startFailure;
        }

        using var process = started;

        using var registration = timer.Token.Register(() => Kill(process));

        try
        {
            var result = await Capture(process, input, progress, caller, timer.Token);

            return result;
        }
        finally
        {
            progress?.Invoke("");

            Kill(process);

            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    private static async Task<Output> Capture(Process process, string? input, Action<string>? progress, CancellationToken caller, CancellationToken token)
    {
        var stdout = Read(process.StandardOutput, progress, token);

        var stderr = Read(process.StandardError, progress, token);

        try
        {
            if (input != null)
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), token);
            }

            process.StandardInput.Close();

            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Drain partial diagnostics before distinguishing the two deadlines.
        }

        var output = await stdout;

        var errors = await stderr;

        caller.ThrowIfCancellationRequested();

        if (token.IsCancellationRequested)
        {
            Output timeout = new("Process timed out.", OutputKind.Uncertain, TimedOut: true, Truncated: output.Truncated || errors.Truncated)
            {
                Stdout = output.Text,
                Stderr = errors.Text
            };

            return timeout;
        }

        var kind = process.ExitCode == 0 ? OutputKind.Success : OutputKind.Failure;

        Output processOutput = new(output.Text + errors.Text, kind, ExitCode: process.ExitCode,
            Truncated: output.Truncated || errors.Truncated)
        {
            Stdout = output.Text,
            Stderr = errors.Text
        };

        return processOutput;
    }
}
