using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class ReplayToolTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();

    private Toolbox Box(string folder)
    {
        var root = _temp.CreateSubdirectory(folder).FullName;

        var policy = new Policy(root, new(Profile.Project));

        Toolbox boxResult = new(root, new Skills([]), policy);

        return boxResult;
    }

    [Fact]
    public async Task MissingFilesProvideStableErrorsWithoutPrivatePaths()
    {
        var read = new Call(BuiltinToolNames.ReadFile, """{"path":"missing.txt"}""");

        var one = await Box("one").ExecuteAsync(read, default);

        var two = await Box("two").ExecuteAsync(read, default);

        Assert.True(one.Failed);

        Assert.DoesNotContain(_temp.FullName, one.Text);

        Assert.Equal(one, two);
    }

    [Fact]
    public async Task LargeResultsHaveRepeatableReferencesAndSessionLocalContent()
    {
        var one = Box("one");

        var two = Box("two");

        var file = new string('a', 3000) + " result";

        var find = new Call(BuiltinToolNames.SearchContent, """{"query":"result"}""");

        File.WriteAllText(Path.Combine(_temp.FullName, "one", "file"), file);

        File.WriteAllText(Path.Combine(_temp.FullName, "two", "file"), file);

        var a = await one.ExecuteAsync(find, default);

        Assert.NotNull(a.Reference);

        var retrieve = new Call(BuiltinToolNames.GetOutput, Wire.Encode(new
        {
            id = a.Reference
        }));

        Assert.True((await two.ExecuteAsync(retrieve, default)).Failed);

        var b = await two.ExecuteAsync(find, default);

        Assert.Equal(a.Reference, b.Reference);

        Assert.Contains(file, (await two.ExecuteAsync(retrieve, default)).Text);
    }

    public void Dispose()
    {
        _temp.Delete(true);
    }
}
