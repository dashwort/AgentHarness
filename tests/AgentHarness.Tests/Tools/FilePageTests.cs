using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class FilePageTests
{
    [Fact]
    public async Task ReadTailAndExplicitRangeWithoutSendingWholeFile()
    {
        var dir = Directory.CreateTempSubdirectory();

        try
        {
            await Verify(dir.FullName);
        }
        finally { dir.Delete(true); }
    }

    static async Task Verify(string path)
    {
        await File.WriteAllTextAsync(Path.Combine(path, "log"), new string('π', 70001) + "done");

        var policy = new Policy(path, new());

        var tools = new Toolbox(path, new Skills([]), policy);

        async Task<string> Read(int offset, int limit)
        {
            string returnValue = (await tools.ExecuteAsync(new(BuiltinToolNames.ReadFile, Wire.Encode(new
            {
                path = "log",
                offset,
                limit
            })), default)).Text;

            return returnValue;
        }

        Assert.Equal("done", await Read(-4, 100));

        Assert.Equal("ππd", await Read(-6, 3));

        Assert.Equal("πd", await Read(70000, 2));

        Assert.Equal("", await Read(80000, 2));

        Assert.Contains("offset", await Read(0, 64000));
    }
}
