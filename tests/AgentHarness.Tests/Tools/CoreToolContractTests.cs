using AgentHarness.Protocol;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class CoreToolContractTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly List<Call> _reviews = [];
    private static readonly string[] Reads = ["list_directory", "search_content", "read_file"];
    private static readonly string[] Project = [.. Reads, "write_file", "edit_file", "run_command"];

    private Toolbox Create(Profile mode, IEnumerable<string>? selected = null)
    {
        var policy = new Policy(_root, new(mode), (call, _) =>
        {
            _reviews.Add(call);

            var approval = ValueTask.FromResult(true);

            return approval;
        });

        var box = new Toolbox(_root, new Skills([]), policy, enabledTools: selected,
            runHost: (_, _) => ValueTask.FromResult(new Output("ok", ExitCode: 0)));

        return box;
    }

    [Theory]
    [InlineData(Profile.ReadOnly)]
    [InlineData(Profile.Project)]
    [InlineData(Profile.FullAccess)]
    public void InitialSurfaceContainsOnlyCoreToolsAndDiscovery(Profile mode)
    {
        var box = Create(mode);

        var expected = mode == Profile.ReadOnly ? Reads : Project;

        Assert.Equal([.. expected, BuiltinToolNames.SearchTools], box.Tools.Where(t => t.Initial).Select(t => t.Name));
    }

    [Fact]
    public async Task CreateNeverOverwritesOrPromptsAndEditRequiresOneFreshMatch()
    {
        var box = Create(Profile.Project);

        var create = new Call("write_file", """{"path":"a.txt","content":"one one"}""");

        Assert.False((await box.ExecuteAsync(create, default)).Failed);

        _reviews.Clear();

        var collision = await box.ExecuteAsync(create, default);

        Assert.Equal("File already exists. Use edit_file to change it.", collision.Text);

        Assert.Empty(_reviews);

        Assert.Equal("one one", await File.ReadAllTextAsync(Path.Combine(_root, "a.txt")));

        var ambiguous = new Call("edit_file", """{"path":"a.txt","old":"one","new":"two"}""");

        var stale = new Call("edit_file", """{"path":"a.txt","old":"missing","new":"two"}""");

        foreach (var call in new[] { ambiguous, stale })
        {
            var failure = await box.ExecuteAsync(call, default);

            Assert.True(failure.Failed);

            Assert.Contains("read_file", failure.Text);

            Assert.Equal("one one", await File.ReadAllTextAsync(Path.Combine(_root, "a.txt")));
        }

        var edit = new Call("edit_file", """{"path":"a.txt","old":"one one","new":"two"}""");

        Assert.False((await box.ExecuteAsync(edit, default)).Failed);

        Assert.Equal("two", await File.ReadAllTextAsync(Path.Combine(_root, "a.txt")));
    }

    [Fact]
    public async Task CompetingCreatesHaveOneWinnerAndLeaveNoTemporaryFiles()
    {
        var box = Create(Profile.Project);

        var calls = new[]
        {
            new Call("write_file", """{"path":"race.txt","content":"first"}"""),
            new Call("write_file", """{"path":"race.txt","content":"second"}""")
        };

        var results = await Task.WhenAll(calls.Select(call => box.ExecuteAsync(call, default).AsTask()));

        Assert.Single(results, result => !result.Failed);

        Assert.Single(results, result => result.Failed);

        Assert.Single(Directory.GetFiles(_root));

        Assert.Contains(await File.ReadAllTextAsync(Path.Combine(_root, "race.txt")), new[] { "first", "second" });
    }

    [Fact]
    public async Task ExistingFileExplainsWhenEditingIsDisabled()
    {
        var box = Create(Profile.Project, ["write_file"]);

        await File.WriteAllTextAsync(Path.Combine(_root, "a.txt"), "");

        var result = await box.ExecuteAsync(new("write_file", """{"path":"a.txt","content":"new"}"""), default);

        Assert.True(result.Failed);

        Assert.Contains("editing is unavailable", result.Text, StringComparison.OrdinalIgnoreCase);

        Assert.Equal("", await File.ReadAllTextAsync(Path.Combine(_root, "a.txt")));
    }

    [Fact]
    public async Task NegativeReadLimitUsesTheDefaultPage()
    {
        var box = Create(Profile.ReadOnly);

        await File.WriteAllTextAsync(Path.Combine(_root, "a.txt"), "red");

        var result = await box.ExecuteAsync(new("read_file", """{"path":"a.txt","limit":-1}"""), default);

        Assert.Equal("red", result.Text);
    }

    [Fact]
    public async Task AbsoluteRootExplainsTheRelativePathRequirement()
    {
        var box = Create(Profile.ReadOnly);

        var result = await box.ExecuteAsync(new("search_content", """{"query":"x","path":"/"}"""), default);

        Assert.True(result.Failed);

        Assert.Contains("project-relative", result.Text);
    }

    [Fact]
    public async Task LargeCommandOutputCanBeReadInPages()
    {
        var policy = new Policy(_root, new(Profile.Project), (_, _) => ValueTask.FromResult(true));

        var box = new Toolbox(_root, new Skills([]), policy, output: new OutputStore(pageSize: 100),
            runHost: (_, _) => ValueTask.FromResult(new Output("", OutputKind.Failure, ExitCode: 7)
            {
                Stdout = new string('x', 5000),
                Stderr = "error"
            }));

        var result = await box.ExecuteAsync(new("run_command", """{"command":"test"}"""), default);

        Assert.Equal(7, result.ExitCode);

        Assert.NotNull(result.Reference);

        var page = await box.ExecuteAsync(new("get_output", Wire.Encode(new
        {
            id = result.Reference,
            offset = 100,
            limit = 100
        })), default);

        Assert.Equal(100, page.Text.Length);

        Assert.Contains("x", page.Text);

        var end = await box.ExecuteAsync(new("get_output", Wire.Encode(new
        {
            id = result.Reference,
            offset = -100,
            limit = 100
        })), default);

        Assert.Contains("error", end.Text);
    }

    [Fact]
    public async Task FullAccessDoesNotExposeRetiredExecutionTools()
    {
        var box = Create(Profile.FullAccess);

        foreach (string name in new[] { "git_diff", "launch_app", "execute_code", "task_run" })
        {
            Assert.DoesNotContain(box.Tools, tool => tool.Name == name);

            Assert.True((await box.ExecuteAsync(new(name), default)).Denied);
        }
    }

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }
}
