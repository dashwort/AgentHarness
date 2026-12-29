using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class FileSearchTests
{
    [Fact]
    public async Task RetainsContinuationWhenPageIsLarge()
    {
        var directory = Directory.CreateTempSubdirectory();

        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "long"), new string('x', 6000));

            var policy = new Policy(directory.FullName, new());

            var tools = new Toolbox(directory.FullName, new Skills([]), policy, pageSize: 3200);

            var result = await tools.ExecuteAsync(new(BuiltinToolNames.ReadFile, """{"path":"long"}"""), default);

            Assert.Contains("Continue at offset 3200", result.Text);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task SearchesAnExplicitFilePath()
    {
        var directory = Directory.CreateTempSubdirectory();

        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "log.txt"), "before\nreceipt 8206\nafter");

            var policy = new Policy(directory.FullName, new());

            var tools = new Toolbox(directory.FullName, new Skills([]), policy);

            var result = await tools.ExecuteAsync(new(BuiltinToolNames.SearchContent, Wire.Encode(new
            {
                path = "log.txt",
                query = "receipt"
            })), default);

            Assert.False(result.Failed);

            Assert.Contains("log.txt:2:receipt 8206", result.Text);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
