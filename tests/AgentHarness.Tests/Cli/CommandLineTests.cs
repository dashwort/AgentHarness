using AgentHarness.Cli.Configuration;
using Xunit;

namespace AgentHarness.Tests.Cli;

public class CommandLineTests
{
    [Theory]
    [InlineData("--provider", "fake")]
    [InlineData("--reply", "preview")]
    public void RejectsRetiredOptions(string option, string value)
    {
        Assert.Throws<ArgumentException>(() => Options.Parse(["run", "objective", option, value]));
    }

    [Theory]
    [InlineData("resume")]
    [InlineData("run")]
    [InlineData("other")]
    public void RejectsIncompleteCommandsBeforeProviderResolution(string command)
    {
        Assert.Throws<ArgumentException>(() => Options.Parse([command]));
    }

    [Fact]
    public void RejectsIgnoredResumeArguments()
    {
        Assert.Throws<ArgumentException>(() => Options.Parse(["resume", "one", "two"]));

        Assert.Throws<ArgumentException>(() => Options.Parse(["resume", "one", "--id", "two"]));

        Assert.Throws<ArgumentException>(() => Options.Parse(["resume", "one", "--explanation", "without decision"]));
    }

    [Fact]
    public void RejectsNewChecksOnResume()
    {
        Assert.Throws<ArgumentException>(() => Options.Parse(["resume", "one", "--check", "example"]));
    }

    [Fact]
    public void RedirectsEvaluationToItsOwnTool()
    {
        var error = Assert.Throws<ArgumentException>(() => Options.Parse(["eval", "run"]));

        Assert.Contains("agentharness-eval", error.Message);
    }

    [Fact]
    public void RejectsRetiredCommand()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            Options.Parse(["command", "tail 3 notes", "--json"]));

        Assert.Contains("run_command", error.Message);
    }
}
