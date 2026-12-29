using System.Net;

namespace AgentHarness.Tests.Models;

internal sealed class ResponsesSequenceHandler : HttpMessageHandler
{
    private readonly Queue<string> _streams;
    private readonly HttpStatusCode _status;

    internal ResponsesSequenceHandler(params string[] streams)
    {
        _streams = new(streams);

        _status = HttpStatusCode.OK;
    }

    internal ResponsesSequenceHandler(HttpStatusCode status)
    {
        _streams = new();

        _status = status;
    }

    internal string Body { get; private set; } = "";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Body = await request.Content!.ReadAsStringAsync(token);

        string body = "";

        if (_streams.Count > 0)
        {
            body = _streams.Dequeue();
        }

        var response = new HttpResponseMessage(_status) { Content = new StringContent(body) };

        return response;
    }
}
