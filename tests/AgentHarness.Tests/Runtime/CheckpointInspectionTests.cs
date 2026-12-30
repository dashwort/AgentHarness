using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Domain;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class CheckpointInspectionTests : IDisposable
{
    private const string Id = "inspect";

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    public void Dispose() => _root.Delete(true);

    [Fact]
    public async Task ReadersSeeOneCompleteRevisionWhileTheWriterAppends()
    {
        var writer = new Sessions(_root.FullName, Id);

        var reader = new Sessions(_root.FullName);

        var active = SessionTransitions.Start(new(Id, "check"), "project", "model", null);

        await using (await writer.LeaseAsync(Id, default))
        {
            Assert.Null(await writer.LoadAsync(Id, default));

            await writer.SaveAsync(active, default);

            for (int index = 1; index <= 16; index++)
            {
                var decision = new RecoveryDecision(RecoveryAction.Extend, Turns: 1).For(active, $"extend-{index}");

                active = SessionTransitions.Apply(active, new RecoveryRequested(decision, DateTimeOffset.UtcNow));

                await RaceCommit(writer, reader, active);
            }
        }

        var final = await reader.LoadAsync(Id, default);

        Assert.Equal(16, final!.Recoveries.Length);

        Assert.Equal(16, File.ReadAllLines(Path.Combine(_root.FullName, Id, "history.jsonl")).Length);
    }

    private static async Task RaceCommit(Sessions writer, Sessions reader, State next)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var inspecting = Task.Run(async () =>
        {
            await start.Task;

            var summary = await writer.InspectAsync(Id, default);

            Assert.InRange(summary.Revision, next.Revision - 1, next.Revision);
        });

        var loading = Task.Run(async () =>
        {
            await start.Task;

            var state = await reader.LoadAsync(Id, default);

            Assert.InRange(state!.Revision, next.Revision - 1, next.Revision);

            Assert.Equal(state.Revision, state.Recoveries.Length);
        });

        start.SetResult();

        await Task.WhenAll(inspecting, loading, writer.SaveAsync(next, default).AsTask());
    }
}
