using AgentHarness.Protocol;
using AgentHarness.Adapters.Models;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class GroupedReadTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenAiReturnsBothReads(bool streaming)
    {
        string body = streaming
            ? """
              data: {"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"name":"read_file","arguments":"{\"path\":"}},{"index":1,"function":{"name":"read_file","arguments":"{\"path\":"}}]}}]}
              data: {"choices":[{"delta":{"tool_calls":[{"index":1,"function":{"arguments":"\"b\"}"}},{"index":0,"function":{"arguments":"\"a\"}"}}]}}]}
              data: {"choices":[{"delta":{},"finish_reason":"tool_calls"}]}
              data: [DONE]
              """
            : """
              {"choices":[{"finish_reason":"tool_calls","message":{"tool_calls":[{"id":"a","function":{"name":"read_file","arguments":"{\"path\":\"a\"}"}},{"id":"b","function":{"name":"read_file","arguments":"{\"path\":\"b\"}"}}]}}]}
              """;

        using var client = new HttpClient(new SequentialToolResponse(body));

        var model = new HttpModel(client, new("sample", Streaming: streaming), new Uri("http://localhost/"), false);

        var calls = new List<Call>();

        await foreach (var delta in model.StreamAsync(new([new("user", "read a and b")], [new(BuiltinToolNames.ReadFile, "read")], 500), default))
        {
            if (delta.Call != null)
            {
                calls.Add(delta.Call);
            }
        }

        Assert.Equal(new[] { "a", "b" }, calls.Select(c => c.Get("path")));
    }
}
