using AgentHarness.Protocol;
using AgentHarness.Adapters.Models;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class SequentialToolTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OllamaProcessesIndexedReads(bool split)
    {
        const string first = """{"function":{"index":0,"name":"read_file","arguments":{"path":"a"}}}""";

        const string second = """{"function":{"index":1,"name":"read_file","arguments":{"path":"b"}}}""";

        static string Chunk(string calls)
        {
            string returnValue = "{\"message\":{\"tool_calls\":[" + calls + "]},\"done\":false}\n";

            return returnValue;
        }

        string chunks = Chunk(first + "," + second);

        if (split)
        {
            chunks = Chunk(first) + Chunk(second);
        }

        var body = chunks + """{"done":true,"eval_count":87}""";

        using var client = new HttpClient(new SequentialToolResponse(body));

        var model = new HttpModel(client, new("sample"), new Uri("http://localhost/"), true);

        var deltas = new List<Delta>();

        await foreach (var item in model.StreamAsync(new([new("user", "read a and b")],
            [new(BuiltinToolNames.ReadFile, "read")], 500), default))
        {
            deltas.Add(item);
        }

        var calls = deltas.Where(x => x.Call != null).Select(x => x.Call!).ToArray();

        Assert.All(calls, call => Assert.Equal(BuiltinToolNames.ReadFile, call.Name));

        Assert.Equal(new[] { "a", "b" }, calls.Select(call => call.Get("path")));

        Assert.Contains(deltas, d => d.OutputTokens == 87);
    }
}
