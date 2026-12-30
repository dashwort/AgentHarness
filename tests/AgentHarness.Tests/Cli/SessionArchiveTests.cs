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

    [Fact]
    public async Task OldDirectAnswerCopiesOnlyOnceAndCannotExecute()
    {
        var store = new Sessions(Path.Combine(_home.FullName, "runs"));

        var file = Path.Combine(store.Folder("old"), "checkpoint.json");

        var original = Save(file, "agentharness-run", null);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync("old", default).AsTask());

        Assert.Equal(0, await Run("inspect"));

        Assert.Equal(0, await Run("migrate", "--to", "copy"));

        var copy = await store.LoadAsync("copy", default);

        Assert.Equal(Reason.Completed, copy!.Stop);

        Assert.Empty(copy.Evidence);

        Assert.Equal("answer", copy.Answer);

        await Assert.ThrowsAsync<IOException>(() => Run("migrate", "--to", "copy"));

        Assert.Equal(original, File.ReadAllBytes(file));
    }

    [Fact]
    public async Task PendingAndUnknownStayUntouched()
    {
        var store = new Sessions(Path.Combine(_home.FullName, "runs"));

        var file = Path.Combine(store.Folder("old"), "checkpoint.json");

        var original = Save(file, "agentharness-run", new("edit"));

        Assert.Equal(0, await Run("inspect"));

        await Assert.ThrowsAsync<InvalidDataException>(() => Run("migrate", "--to", "copy"));

        Assert.False(Directory.Exists(Path.Combine(_home.FullName, "runs", "copy")));

        Assert.Equal(original, File.ReadAllBytes(file));

        original = Save(file, "future", null);

        await Assert.ThrowsAsync<InvalidDataException>(() => Run("inspect"));

        await Assert.ThrowsAsync<InvalidDataException>(() => Run("migrate", "--to", "copy"));

        Assert.Equal(original, File.ReadAllBytes(file));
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
