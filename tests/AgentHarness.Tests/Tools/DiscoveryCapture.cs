using System.Text.Json;

namespace AgentHarness.Tests.Tools;

sealed class DiscoveryCapture : HttpMessageHandler
{
    public string SystemText = "";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));

        SystemText = doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;

        HttpResponseMessage sendAsyncResult = new()
        {
            Content = new StringContent("""{"message":{"content":"ok"},"done":true}""")
        };

        return sendAsyncResult;
    }
}
