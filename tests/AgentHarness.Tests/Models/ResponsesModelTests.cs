using AgentHarness.Adapters.Models;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using Xunit;

namespace AgentHarness.Tests.Models;

public class ResponsesModelTests
{
    [Fact]
    public async Task StreamsDocumentedSummaryTextCallsAndUsage()
    {
        const string stream = """
            data: {"type":"response.reasoning_summary_text.delta","delta":"Brief summary"}

            data: {"type":"response.output_text.delta","delta":"Hello"}

            data: {"type":"response.output_item.done","item":{"type":"function_call","call_id":"call_1","name":"read_file","arguments":"{\"path\":\"a.txt\"}"}}

            data: {"type":"response.completed","response":{"usage":{"input_tokens":42,"output_tokens":7}}}

            """;

        using var handler = new ChatTransportHandler(stream);

        using var http = new HttpClient(handler);

        var model = new OpenAiResponsesModel(http, new("test"), new Uri("https://api.openai.com/v1"), null, true, "high");

        var input = new ModelInput([new("user", "question")], [new(BuiltinToolNames.ReadFile, "Read file")], 100);

        var deltas = new List<Delta>();

        await foreach (var delta in model.StreamAsync(input, default))
        {
            deltas.Add(delta);
        }

        Assert.Contains(deltas, item => item.ReasoningSummary == "Brief summary");

        Assert.Contains(deltas, item => item.Text == "Hello");

        Assert.Contains(deltas, item => item.Call?.Name == BuiltinToolNames.ReadFile);

        Assert.Contains(deltas, item => item.InputTokens == 42 && item.OutputTokens == 7);

        Assert.Contains("summary", handler.Body);

        Assert.Contains("\"effort\":\"high\"", handler.Body);
    }

    [Fact]
    public async Task CarriesEncryptedReasoningAcrossToolCalls()
    {
        const string stream = """
            data: {"type":"response.output_item.done","item":{"type":"reasoning","id":"rs_1","summary":[],"encrypted_content":"opaque-state"}}

            data: {"type":"response.output_item.done","item":{"type":"function_call","call_id":"call_1","name":"read_file","arguments":"{\"path\":\"a.txt\"}"}}

            data: {"type":"response.completed","response":{}}

            """;

        using var handler = new ChatTransportHandler(stream);

        using var http = new HttpClient(handler);

        var model = new OpenAiResponsesModel(http, new("test"), new Uri("https://api.openai.com/v1"), null, true, "high");

        Call? call = null;

        await foreach (var delta in model.StreamAsync(new([new("user", "question")], [], 100), default))
        {
            call = delta.Call ?? call;
        }

        var input = new ModelInput([new("user", "question"), new Message("assistant", Wire.Encode(call)) { ProviderCallId = call!.ProviderCallId },
            new("user", "read_file ok: contents")], [], 100)
        {
            ToolCallIndices = [1]
        };

        await foreach (var _ in model.StreamAsync(input, default))
        {
        }

        Assert.Contains("opaque-state", handler.Body);

        Assert.Contains("function_call_output", handler.Body);

        Assert.Contains(BuiltinToolNames.ReadFile, handler.Body);
    }
}
