namespace AgentHarness.Tests.Runtime;

sealed class SequentialToolResponse(string body) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Task<HttpResponseMessage> returnValue = Task.FromResult(new HttpResponseMessage { Content = new StringContent(body) });

        return returnValue;
    }
}
