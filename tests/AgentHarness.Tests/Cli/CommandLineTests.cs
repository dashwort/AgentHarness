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

    [Fact]
    public void RedirectsEvaluationToItsOwnTool()
    {
        var error = Assert.Throws<ArgumentException>(() => Options.Parse(["eval", "run"]));

        Assert.Contains("agentharness-eval", error.Message);
    }

    [Fact]
    public void RetiredCommandsGiveMigrationGuidance()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            Options.Parse(["command", "tail 3 notes", "--execution", "Managed", "--json"]));

        Assert.Contains("run_command", error.Message);
    }
}
