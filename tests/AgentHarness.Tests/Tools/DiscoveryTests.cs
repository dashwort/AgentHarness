using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Models;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class DiscoveryTests
{
    [Fact]
    public async Task SearchMissDoesNotSuggestUnrelatedTools()
    {
        var root = Path.GetTempPath();

        var policy = new Policy(root, new());

        var box = new Toolbox(root, new Skills([]), policy);

        var result = await box.ExecuteAsync(new(BuiltinToolNames.SearchTools, """{"query":"UnknownSourceSymbol"}"""), default);

        Assert.Empty(result.Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTextProvidersReceiveJsonCallInstructions(bool native)
    {
        var input = new ContextManager().Build(new(new("probe", "test"), "read", "model", [], [], new()),
            [new(BuiltinToolNames.ReadFile, "read")], 8192).Input;

        var handler = new DiscoveryCapture();

        using var client = new HttpClient(handler);

        var model = new HttpModel(client, new("model", Structured: native), new Uri("http://localhost"), true);

        await foreach (var _ in model.StreamAsync(input, default))
        {
        }

        Assert.Equal(!native, handler.SystemText.Contains("\"arguments\""));
    }
}
