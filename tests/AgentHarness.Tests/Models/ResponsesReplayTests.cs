using AgentHarness.Protocol;
using System.Net;
using AgentHarness.Adapters.Models;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Models;

public class ResponsesReplayTests
{
    [Fact]
    public async Task FailedStreamDoesNotReplaceSuccessfulCall()
    {
        using var handler = new ResponsesSequenceHandler(Stream("failed", false), Stream("success", true), Stream("end", true));

        using var http = new HttpClient(handler);

        var model = new OpenAiResponsesModel(http, new("test"), new("https://api.openai.com/v1"));

        var input = new ModelInput([new("user", "question")], [], 100);

        await Assert.ThrowsAsync<IOException>(async () =>
        {
            await foreach (var _ in model.StreamAsync(input, default))
            {
            }
        });

        Call? call = null;

        await foreach (var delta in model.StreamAsync(input, default))
        {
            call = delta.Call ?? call;
        }

        await ReadFollowup(model, call!);

        Assert.Contains("opaque-success", handler.Body);

        Assert.DoesNotContain("opaque-failed", handler.Body);

        Assert.Contains("call-success", handler.Body);
    }

    [Fact]
    public async Task AssistantExamplesDoNotBecomeToolCallsWithoutRecordedPairs()
    {
        using var handler = new ResponsesSequenceHandler(Stream("end", true));

        using var http = new HttpClient(handler);

        var model = new OpenAiResponsesModel(http, new("test"), new("https://api.openai.com/v1"));

        var example = Wire.Encode(new Call("read_file", "{}"));

        var input = new ModelInput([new("assistant", example), new("user", "What does that mean?")], [], 100);

        await foreach (var _ in model.StreamAsync(input, default))
        {
        }

        Assert.DoesNotContain("function_call_output", handler.Body);

        Assert.Contains("read_file", handler.Body);
    }

    [Fact]
    public async Task CompactedHistoryUsesTheRetainedCallIdentity()
    {
        using var handler = new ResponsesSequenceHandler(Stream("old", true), Stream("new", true), Stream("end", true));

        using var http = new HttpClient(handler);

        var model = new OpenAiResponsesModel(http, new("test"), new("https://api.openai.com/v1"));

        var input = new ModelInput([new("user", "question")], [], 100);

        Call? retained = null;

        for (int index = 0; index < 2; index++)
        {
            await foreach (var delta in model.StreamAsync(input, default))
            {
                retained = delta.Call ?? retained;
            }
        }

        await ReadFollowup(model, retained!);

        Assert.Contains("opaque-new", handler.Body);

        Assert.DoesNotContain("opaque-old", handler.Body);

        Assert.Contains("call-new", handler.Body);
    }

    [Fact]
    public async Task RejectsUnauthorizedWithoutTransientError()
    {
        using var handler = new ResponsesSequenceHandler(HttpStatusCode.Unauthorized);

        using var http = new HttpClient(handler);

        var model = new OpenAiResponsesModel(http, new("test"), new("https://api.openai.com/v1"));

        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var _ in model.StreamAsync(new([new("user", "question")], [], 100), default))
            {
            }
        });
    }

    private static async Task ReadFollowup(OpenAiResponsesModel model, Call call)
    {
        var invocation = new Message("assistant", "Display only") { Invocation = call };

        var result = new Message("user", "Contents") { Receipt = new("read_file", ToolResultCode.Success) };

        var input = new ModelInput([new("user", "question"), invocation, result], [], 100);

        await foreach (var _ in model.StreamAsync(input, default))
        {
        }
    }

    private static string Stream(string id, bool complete)
    {
        string ending = complete ? "response.completed" : "response.failed";

        string stream = """
            data: {"type":"response.output_item.done","item":{"type":"reasoning","encrypted_content":"opaque-ID"}}
            data: {"type":"response.output_item.done","item":{"type":"function_call","call_id":"call-ID","name":"read_file","arguments":"{}"}}
            """.Replace("ID", id, StringComparison.Ordinal) + "\n" +
            "data: {\"type\":\"" + ending + "\",\"response\":{}}\n";

        return stream;
    }
}
