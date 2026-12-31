using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Tools;

[Collection("Shell environment")]
public sealed class ShellFallbackTests
{
    [Fact]
    public async Task WindowsWithoutPwshCanStillRunFullAccessCommands()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var root = Directory.CreateTempSubdirectory();

        string? path = Environment.GetEnvironmentVariable("PATH");

        try
        {
            Environment.SetEnvironmentVariable("PATH", root.FullName);

            var policy = new Policy(root.FullName, new(Profile.FullAccess));

            var tools = new Toolbox(root.FullName, new Skills([]), policy);

            Assert.Contains(tools.Tools, tool => tool.Name == "run_command");

            var result = await tools.ExecuteAsync(new("run_command", """{"command":"Write-Output 321"}"""), default);

            Assert.Contains("321", result.Text);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);

            root.Delete(true);
        }
    }
}
