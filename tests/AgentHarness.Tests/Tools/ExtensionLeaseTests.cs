using AgentHarness.Protocol;
using AgentHarness.Tests.Models;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Tests.Runtime;
using Xunit;

namespace AgentHarness.Tests.Tools;

public class ExtensionLeaseTests
{
    [Fact]
    public async Task FailedLeaseAndDuplicateRunPreservePendingSession()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var sessions = new Sessions(root.FullName);

            var tools = new GroupedReadTools();

            var extensions = new SessionExtensions(sessions.Folder("retry"));

            var model = RecordedResponses.From([new(""), new("done")]);

            var runner = new AgentRunner(model, tools, sessions, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()), extensions: extensions);

            var request = new Request("retry", "run", new(Retries: 0));

            Assert.Equal(Reason.ModelError, (await runner.RunAsync(request)).Stop);

            string path = Path.Combine(extensions.Root, "instructions.md");

            File.WriteAllText(path, "valid");

            extensions.Checkpoint();

            await using (await sessions.LeaseAsync("retry", default))
            {
                var saved = (await sessions.LoadAsync("retry", default))!;

                var staged = saved with
                {
                    Revision = saved.Revision + 1,
                    ExtensionSnapshot = extensions.Snapshot
                };

                await sessions.SaveAsync(staged, default);
            }

            await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(request));

            Assert.Equal("valid", File.ReadAllText(path));

            File.WriteAllText(path, "changed");

            await using (await sessions.LeaseAsync("retry", default))
            {
                await Assert.ThrowsAsync<IOException>(() => runner.ResumeAsync("retry"));
            }

            await Assert.ThrowsAsync<InvalidDataException>(() => runner.ResumeAsync("retry"));

            File.WriteAllText(path, "valid");

            Assert.Equal(Reason.Completed, (await runner.ResumeAsync("retry")).Stop);

            Assert.False(Directory.Exists(extensions.Root));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task CleansCompletedOrphansAndRejectsDuplicatesUnderLease()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var sessions = new Sessions(root.FullName);

            var tools = new GroupedReadTools();

            var extensions = new SessionExtensions(sessions.Folder("session"));

            var runner = new AgentRunner(RecordedResponses.From([new("done")]), tools, sessions, new JsonModelProtocol(), new ContextManager(new JsonModelProtocol()), extensions: extensions);

            await using (await sessions.LeaseAsync("session", default))
            {
                await Assert.ThrowsAsync<IOException>(() => runner.RunAsync(new("session", "run")));

                Assert.False(Directory.Exists(extensions.Root));
            }

            Directory.CreateDirectory(extensions.Root);

            await runner.RunAsync(new("session", "run"));

            Assert.False(Directory.Exists(extensions.Root));

            Directory.CreateDirectory(extensions.Root);

            await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(new("session", "duplicate")));

            Assert.False(Directory.Exists(extensions.Root));

            Directory.CreateDirectory(extensions.Root);

            Assert.Equal(Reason.Completed, (await runner.ResumeAsync("session")).Stop);

            Assert.False(Directory.Exists(extensions.Root));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task BrokenSnapshotCannotCommitReconciliation()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var sessions = new Sessions(root.FullName);

            var extensions = new SessionExtensions(sessions.Folder("tx"));

            var tools = new RunnerCounter { ThrowAfterEffect = true };

            var protocol = new JsonModelProtocol();

            var runner = new AgentRunner(new RunnerLoopModel(), tools, sessions, protocol, new ContextManager(protocol), extensions: extensions);

            var pending = await runner.RunAsync(new("tx", "count"));

            File.WriteAllText(Path.Combine(extensions.Root, "changed"), "orphan");

            var decision = new RecoveryDecision(RecoveryAction.Reconcile, "checked").For(pending, "a");

            await Assert.ThrowsAsync<InvalidDataException>(() => runner.RecoverAsync("tx", decision));

            var saved = await sessions.LoadAsync("tx", default);

            Assert.NotNull(saved!.Pending);

            Assert.Empty(saved.Recoveries);

            Assert.NotNull(saved.ExtensionSnapshot);

            var repair = new RecoveryDecision(RecoveryAction.Repair, "restore").For(saved, "repair");

            var restored = await runner.RecoverAsync("tx", repair);

            Assert.Equal(saved.PendingOperation, restored.PendingOperation);

            Assert.False(File.Exists(Path.Combine(extensions.Root, "changed")));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
