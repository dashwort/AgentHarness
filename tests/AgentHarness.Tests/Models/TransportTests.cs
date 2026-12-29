using AgentHarness.Protocol;
using AgentHarness.Adapters.Models;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Application;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Models;

public class TransportTests
{
    [Fact]
    public async Task EmptyResponseFailsWithoutLooping()
    {
        using var http = new HttpClient(new TransportEmpty());

        var model = new HttpModel(http, new("test", Streaming: false), new Uri("http://localhost/"), true);

        using var timer = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));

        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var _ in model.StreamAsync(new([new("user", "test")], [], 20), timer.Token))
            {
            }
        });
    }

    [Fact]
    public async Task ResumingAcrossEndpointsFailsClosed()
    {
        var root = Directory.CreateTempSubdirectory().FullName;

        try
        {
            var sessions = new Sessions(root);

            using var client = new HttpClient(new TransportEmpty());

            var policy = new Policy(root, new());

            var tools = new Toolbox(root, new Skills([]), policy);

            AgentRunner Make(string path)
            {
                AgentRunner returnValue = new(new HttpModel(client, new("test", Streaming: false), new(path), true),
                tools, sessions, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()));

                return returnValue;
            }

            await Make("http://localhost/a").RunAsync(new("one", "check", new(Seconds: 1)));

            var changed = await Make("http://localhost/b").ResumeAsync("one");

            Assert.Equal(Reason.ConfigurationChanged, changed.Stop);
        }
        finally { Directory.Delete(root, true); }
    }
}
