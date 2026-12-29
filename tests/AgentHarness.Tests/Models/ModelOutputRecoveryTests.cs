using AgentHarness.Protocol;
using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Tests.Runtime;
using Xunit;

namespace AgentHarness.Tests.Models;

public class ModelOutputRecoveryTests
{
    [Theory]
    [InlineData("Return the exact text of notes.txt", "abc\n</function>\n</tool_call>", "abc\n</function>\n</tool_call>")]
    [InlineData("Echo the contents of notes.txt", "abc\n</function>\n</tool_call>", "abc\n</function>\n</tool_call>")]
    [InlineData("Return exactly one number", "10\n</function>\n</tool_call>", "10")]
    [InlineData("Return the exact content of notes.txt.", "abc\n</function>\n</tool_call>", "abc\n</function>\n</tool_call>")]
    [InlineData("Copy the file verbatim.", "abc\n</function>\n</tool_call>", "abc\n</function>\n</tool_call>")]
    [InlineData("Return the value", "abc\r\n</function>\r\n</tool_call>  \r\n", "abc")]
    [InlineData("Return XML closing tags", "</function>\n</tool_call>", "</function>\n</tool_call>")]
    public async Task HandlesTrailingMarkup(string objective, string reply, string expected)
    {
        var tools = new RunnerCounter();

        var runner = new AgentRunner(RecordedResponses.From([new(reply)]), tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("suffix", objective));

        Assert.Equal(expected, state.Answer);
    }

    [Fact]
    public async Task TextToolCallsCountTheirOriginalOutputOnce()
    {
        const string command = """{"name":"count","arguments":{}}""";

        var model = RecordedResponses.From([new(command), new("done", OutputTokens: 1)]);

        var tools = new RunnerCounter();

        var protocol = new JsonModelProtocol();

        var runner = new AgentRunner(model, tools, new RunnerStore(), protocol, new ContextManager(protocol));

        var state = await runner.RunAsync(new("tokens", "Count once"));

        Assert.Equal(1, tools.Count);

        Assert.Equal(TextBudget.Estimate(command) + 1, state.Metrics.OutputTokens);
    }

    [Fact]
    public async Task RetriesAnEmptyResponse()
    {
        var model = RecordedResponses.From([new(""), new("done")]);

        var tools = new RunnerCounter();

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("empty", "say done"));

        Assert.Equal(Reason.Completed, state.Stop);

        Assert.Equal("done", state.Answer);

        Assert.Equal(1, state.Metrics.Retries);
    }

    [Fact]
    public async Task RemovesLeakedToolClosingTags()
    {
        var model = RecordedResponses.From([new("value\n</parameter>\n</function>\n</tool_call>")]);

        var tools = new RunnerCounter();

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("tags", "Return the value only"));

        Assert.Equal("value", state.Answer);
    }

    [Fact]
    public async Task PreservesRequestedMarkup()
    {
        const string markup = "value\n</parameter>\n</function>\n</tool_call>";

        var model = RecordedResponses.From([new(markup)]);

        var tools = new RunnerCounter();

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("literal", "Return this literal text: " + markup));

        Assert.Equal(markup, state.Answer);
    }

    [Fact]
    public async Task PreservesCompleteXmlWithoutLiteralTagsInObjective()
    {
        const string markup = "<function><parameter>value\n</parameter>\n</function>\n</tool_call>";

        var model = RecordedResponses.From([new(markup)]);

        var tools = new RunnerCounter();

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("xml", "Return XML with function and parameter elements"));

        Assert.Equal(markup, state.Answer);
    }

    [Fact]
    public async Task RetriesAnAnswerContainingOnlyLeakedTags()
    {
        var model = RecordedResponses.From([new("\n</parameter>\n</function>\n</tool_call>", InputTokens: 12, OutputTokens: 4),
            new("done", InputTokens: 10, OutputTokens: 1)]);

        var tools = new RunnerCounter();

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("tags-only", "Say done"));

        Assert.Equal(Reason.Completed, state.Stop);

        Assert.Equal("done", state.Answer);

        Assert.Equal(22, state.Metrics.InputTokens);

        Assert.Equal(5, state.Metrics.OutputTokens);
    }

    [Fact]
    public async Task DoesNotRetryWhenTheTokenBudgetIsExhausted()
    {
        var model = RecordedResponses.From([new("", InputTokens: 4999, OutputTokens: 1), new("done")]);

        var tools = new RunnerCounter();

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("budget", "Say done", new Limits(Tokens: 5000)));

        Assert.Equal(Reason.TokenLimit, state.Stop);

        Assert.Equal(1, state.Metrics.ModelCalls);
    }

    [Fact]
    public async Task RetriesBareClosingTags()
    {
        var model = RecordedResponses.From([new("</parameter>\n</function>\n</tool_call>"), new("done")]);

        var tools = new RunnerCounter();

        var runner = new AgentRunner(model, tools, new RunnerStore(), new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

        var state = await runner.RunAsync(new("bare", "Say done"));

        Assert.Equal("done", state.Answer);
    }
}
