using AgentHarness.Core.Application;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class RepeatReadTests
{
    [Fact]
    public async Task GuidesTheModelAfterAnUnchangedRead()
    {
        var tools = new GroupedReadTools();

        var runner = new AgentRunner(new RepeatReadModel(), tools, tools, tools, new RunnerStore(), new ContextManager());

        var state = await runner.RunAsync(new("repeat", "read a"));

        Assert.Equal("guided", state.Answer);
    }
}
