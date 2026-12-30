using System.Net;
using Xunit;

namespace AgentHarness.Tests.Models;

class ModelHandler(bool ollama) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var input = await request.Content!.ReadAsStringAsync(token);

        if (ollama)
        {
            Assert.Contains("\"think\":false", input);
        }

        using var json = System.Text.Json.JsonDocument.Parse(input);

        var messages = json.RootElement.GetProperty("messages");

        Assert.Equal("tool", messages[2].GetProperty("role").GetString());

        var requestCall = messages[1].GetProperty("tool_calls")[0];

        Assert.Equal("read_file", requestCall.GetProperty("function").GetProperty("name").GetString());

        if (!ollama)
        {
            Assert.Equal(requestCall.GetProperty("id").GetString(), messages[2].GetProperty("tool_call_id").GetString());
        }

        var body = ollama ? """
                {"message":{"tool_calls":[{"function":{"name":"read_file","arguments":{"path":"a"}}}]},"done":false}
                {"done":true,"eval_count":2}
                """ : """
                data: {"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"name":"read_file","arguments":"{\"path\":"}}]}}]}

                data: {"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"a\"}"}}]}}]}

                data: {"choices":[{"delta":{},"finish_reason":"tool_calls"}]}

                data: {"choices":[],"usage":{"completion_tokens":2}}

                data: [DONE]
                """;

        HttpResponseMessage sendAsyncResult = new(HttpStatusCode.OK)
        {
            Content = new StringContent(body)
        };

        return sendAsyncResult;
    }
}
