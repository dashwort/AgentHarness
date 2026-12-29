using AgentHarness.Cli.Hosting;
using AgentHarness.Core.Domain;
using Xunit;

namespace AgentHarness.Tests.Cli;

public sealed class TerminalDecisionTests
{
    [Fact]
    public void TerminalDecisionsAreBoundToOneRequest()
    {
        var first = new Call("run_command", """{"invocation":"12345678abcd"}""");

        var second = new Call("run_command", """{"invocation":"87654321abcd"}""");

        string answer = CliWorkspace.RunOnceAnswer(first);

        Assert.NotEqual("y", answer);

        Assert.NotEqual(answer, CliWorkspace.RunOnceAnswer(second));
    }
}
