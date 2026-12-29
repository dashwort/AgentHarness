using AgentHarness.Protocol;
using AgentHarness.Application;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class RepeatReadTests
{
    [Fact]
    public async Task GuidesTheModelAfterAnUnchangedRead()
    {
        var tools = new GroupedReadTools();

        var runner = new AgentRunner(new RepeatReadModel(), tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("repeat", "read a"));

        Assert.Equal("guided", state.Answer);
    }
}
