using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Cli.Configuration;
using AgentHarness.Cli.Hosting;
using AgentHarness.Domain;
using AgentHarness.Protocol;
using Xunit;

namespace AgentHarness.Tests.Cli;

public sealed class SessionArchiveTests : IDisposable
{
    private readonly DirectoryInfo _home = Directory.CreateTempSubdirectory();

    [Theory]
    [InlineData("agentharness-run", false)]
    [InlineData("agentharness-run", true)]
    [InlineData("agentharness-run-v2", false)]
    [InlineData("agentharness-run-v3", false)]
    [InlineData("agentharness-run-v3", true)]
    [InlineData("future", false)]
    public async Task UnsupportedSessionsStayUntouched(string format, bool pending)
    {
        var store = new Sessions(Path.Combine(_home.FullName, "runs"));

        var file = Path.Combine(store.Folder("old"), "checkpoint.json");

        Call? operation = null;

        if (pending)
        {
            operation = new("edit");
        }

        var original = Save(file, format, operation);

        await Assert.ThrowsAsync<InvalidDataException>(() => Run("inspect"));

        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync("old", default).AsTask());

        Assert.Equal(original, File.ReadAllBytes(file));
    }

    [Fact]
    public void RemovedMigrationIsRejected()
    {
        Assert.Throws<ArgumentException>(() => Options.Parse(["migrate", "old", "--to", "copy"]));

        Assert.Throws<ArgumentException>(() => Options.Parse(["inspect", "old", "--to", "copy"]));

        Assert.DoesNotContain("migrate", Options.Help);
    }

    [Fact]
    public async Task InspectionShowsPlanWithoutChangingCheckpoint()
    {
        var store = new Sessions(Path.Combine(_home.FullName, "runs"));

        var state = new State(new("old", "test"), "", "", [], [], new()) { Plan = new(["Check inputs"]) };

        await using var lease = await store.LeaseAsync("old", default);

        await store.LoadAsync("old", default);

        await store.SaveAsync(state, default);

        var path = Path.Combine(store.Folder("old"), "checkpoint.json");

        var original = File.ReadAllBytes(path);

        var summary = await store.InspectAsync("old", default);

        Assert.Contains("Check inputs", Wire.Encode(summary));

        Assert.Equal(0, await Run("inspect"));

        Assert.Equal(original, File.ReadAllBytes(path));
    }

    private Task<int> Run(string mode, params string[] args)
    {
        var (options, words) = Options.Parse([mode, "old", "--state", _home.FullName, .. args]);

        var task = new CliApplication(options, words).Run(default);

        return task;
    }

    private static byte[] Save(string path, string format, Call? pending)
    {
        var state = new State(new("old", "test"), "profile", "model", [], [], new(), pending, Reason.Completed, "answer")
        {
            Outcome = TaskOutcome.Answered
        };

        File.WriteAllText(path, Wire.Encode(new
        {
            format,
            state
        }));

        var bytes = File.ReadAllBytes(path);

        return bytes;
    }

    public void Dispose()
    {
        _home.Delete(true);
    }
}
