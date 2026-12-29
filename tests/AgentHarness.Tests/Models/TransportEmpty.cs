namespace AgentHarness.Tests.Models;

sealed class TransportEmpty : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Task<HttpResponseMessage> returnValue = Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(" ") });

        return returnValue;
    }
}
