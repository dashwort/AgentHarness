using AgentHarness.Adapters.CodeExecution;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class ConsoleLimitsTests
{
    [Fact]
    public async Task TimeoutKeepsDiagnosticAndTruncationKeepsTail()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var timeout = await Processes.Run(Environment.CurrentDirectory, "pwsh",
            ["-NoProfile", "-Command", "[Console]::Error.WriteLine('before'); Start-Sleep 20"], 3, default);

        Assert.True(timeout.TimedOut);

        Assert.Contains("before", timeout.Stderr);

        var result = await Processes.Run(Environment.CurrentDirectory, "pwsh",
            ["-NoProfile", "-Command", "[Console]::Write(('a' * 1000001) + 'hidden failure')"], 10, default);

        Assert.True(result.Truncated);

        Assert.EndsWith("hidden failure", result.Stdout);
    }

    [Fact]
    public async Task ProgressIsTransientAndBothStreamsAreDrained()
    {
        var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();

        bool windows = OperatingSystem.IsWindows();

        string shell = windows ? "pwsh" : "sh";

        string script = windows ? "'ok'; [Console]::Error.WriteLine('bad'); exit 7" : "echo ok; echo bad >&2; exit 7";

        var result = await Processes.Run(Environment.CurrentDirectory, shell, ["-c", script], 10, default, progress: lines.Enqueue);

        Assert.Equal(7, result.ExitCode);

        Assert.Contains("bad", result.Stderr);

        Assert.Contains(lines, line => line.Contains("ok"));

        Assert.Equal("", lines.Last());
    }

    [Fact]
    public async Task ShorterDeadlineWins()
    {
        bool windows = OperatingSystem.IsWindows();

        string shell = windows ? "pwsh" : "sh";

        string wait = windows ? "Start-Sleep 30" : "sleep 30";

        var result = await Processes.Run(Environment.CurrentDirectory, shell, ["-c", wait], 1, default);

        Assert.True(result.TimedOut);

        Assert.Null(result.ExitCode);

        using var stop = new CancellationTokenSource(500);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await Processes.Run(Environment.CurrentDirectory, shell, ["-c", wait], 20, stop.Token));
    }

    [Fact]
    public async Task InvalidTimeoutNeverStartsProcess()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await Processes.Run(Environment.CurrentDirectory, "invalid-program", [], 0, default));
    }
}
