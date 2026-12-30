using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class AdapterTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory().FullName;

    [Fact]
    public async Task LimitsWorkspaceAndSurfacesToolsOnDemand()
    {
        var policy = new Policy(_root, new(Profile.Project));

        Assert.False(await policy.AllowAsync(new(BuiltinToolNames.WriteFile, """{"path":"../oops"}"""), default));

        Assert.False(await policy.AllowAsync(new(BuiltinToolNames.RunCommand), default));

        Assert.False(await policy.AllowAsync(new("custom"), default));

        Assert.True(await policy.AllowAsync(new(BuiltinToolNames.WriteFile, """{"path":"a.txt"}"""), default));

        var tools = new Toolbox(_root, new Skills([]), policy);

        string[] expected = [BuiltinToolNames.ListDirectory, BuiltinToolNames.SearchContent, BuiltinToolNames.ReadFile,
            BuiltinToolNames.WriteFile, BuiltinToolNames.EditFile, BuiltinToolNames.SearchTools];

        Assert.Equal(expected, tools.Tools.Where(t => t.Initial).Select(t => t.Name));

        var found = await tools.ExecuteAsync(new(BuiltinToolNames.SearchTools, """{"query":"workflow"}"""), default);

        Assert.Contains("search_skills ", found.Text);

        Assert.True((await tools.ExecuteAsync(new(BuiltinToolNames.WriteFile, """{"path":"../oops"}"""), default)).Denied);
    }

    [Theory]
    [InlineData(Profile.ReadOnly, true, false)]
    [InlineData(Profile.Project, true, true)]
    [InlineData(Profile.FullAccess, true, true)]
    [InlineData(Profile.Project, false, false)]
    public void AdvertisesFileCreationWhenWritesAreAvailable(Profile profile, bool filesystem, bool initial)
    {
        var policy = new Policy(_root, new(profile, filesystem));

        var tools = new Toolbox(_root, new Skills([]), policy);

        Assert.Equal(initial, tools.Tools.Any(tool => tool.Name == BuiltinToolNames.WriteFile && tool.Initial));
    }

    [Fact]
    public async Task RejectsLinksAndProtectsSkillResources()
    {
        Directory.CreateDirectory(Path.Combine(_root, "example"));

        File.WriteAllText(Path.Combine(_root, "example", "SKILL.md"), "---\nname: example\ndescription: Test skill\n---\nBody");

        var skills = new Skills([_root]);

        Assert.Contains("Body", await skills.LoadAsync("example", null, default));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            skills.LoadAsync("example", "../bad", default).AsTask());
    }

    [Fact]
    public async Task RoundTripsCheckpointsAndRedactsEvents()
    {
        var sessions = new Sessions(_root);

        var state = new State(new("abc", "goal"), "read", "test", [], [], new());

        await using var lease = await sessions.LeaseAsync("abc", default);

        await sessions.LoadAsync("abc", default);

        await sessions.SaveAsync(state, default);

        Assert.Equal("goal", (await sessions.LoadAsync("abc", default))!.Request.Objective);

        await using (var trace = new SessionTrace(sessions.Folder("abc")))
        {
            await trace.ObserveAsync(new("abc", "delta", "sk-abcdef123456789"), default);
        }

        Assert.DoesNotContain("abcdef", File.ReadAllText(Path.Combine(_root, "abc", "trace.jsonl")));
    }

    [Fact]
    public async Task NewLeaseRefreshesCheckpointAfterAnotherWriter()
    {
        var original = new Sessions(_root, "one");

        var other = new Sessions(_root, "one");

        var state = new State(new("one", "first"), "", "", [], [], new());

        await using (await original.LeaseAsync("one", default))
        {
            await original.LoadAsync("one", default);

            await original.SaveAsync(state, default);
        }

        await using (await other.LeaseAsync("one", default))
        {
            var previous = await other.LoadAsync("one", default);

            await other.SaveAsync(previous! with
            {
                Revision = 2
            }, default);
        }

        await using (await original.LeaseAsync("one", default))
        {
            var latest = await original.LoadAsync("one", default);

            Assert.Equal(2, latest!.Revision);

            await original.SaveAsync(latest, default);
        }
    }

    [Fact]
    public async Task ConcurrentCheckpointChangeCannotBeSilentlyOverwritten()
    {
        var store = new Sessions(_root, "one");

        var state = new State(new("one", "first"), "", "", [], [], new());

        await using var lease = await store.LeaseAsync("one", default);

        await store.LoadAsync("one", default);

        await store.SaveAsync(state, default);

        var file = Path.Combine(_root, "one", "checkpoint.json");

        var external = (await File.ReadAllTextAsync(file)).Replace("first", "other");

        await File.WriteAllTextAsync(file, external);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(state, default).AsTask());

        Assert.Equal(external, await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task RejectsUnmarkedCheckpointWithoutModifyingIt()
    {
        var sessions = new Sessions(_root);

        var checkpoint = Path.Combine(sessions.Folder("old"), "checkpoint.json");

        const string obsolete = """{"request":{"id":"old","objective":"hello"}}""";

        await File.WriteAllTextAsync(checkpoint, obsolete);

        await using var lease = await sessions.LeaseAsync("old", default);

        await Assert.ThrowsAsync<InvalidDataException>(() => sessions.LoadAsync("old", default).AsTask());

        var replacement = new State(new("old", "new"), "", "", [], [], new());

        await Assert.ThrowsAsync<InvalidOperationException>(() => sessions.SaveAsync(replacement, default).AsTask());

        Assert.Equal(obsolete, await File.ReadAllTextAsync(checkpoint));
    }

    [Fact]
    public async Task NewStoreDoesNotAcceptUnversionedDataForExecution()
    {
        var sessions = new Sessions(_root);

        var state = new State(new("past", "old"), "", "", [], [], new());

        var file = Path.Combine(sessions.Folder("past"), "checkpoint.json");

        string raw = AgentHarness.Protocol.Wire.Encode(new
        {
            format = "agentharness-run",
            state
        });

        await File.WriteAllTextAsync(file, raw);

        await Assert.ThrowsAsync<InvalidDataException>(() => sessions.LoadAsync("past", default).AsTask());

        Assert.Equal(raw, await File.ReadAllTextAsync(file));
    }

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }
}
