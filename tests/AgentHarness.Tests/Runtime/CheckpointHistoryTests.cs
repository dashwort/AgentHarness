using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Domain;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public sealed class CheckpointHistoryTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    private Sessions Store => new(_root.FullName);

    private string Checkpoint => Path.Combine(_root.FullName, "run", "checkpoint.json");

    private string History => Path.Combine(_root.FullName, "run", "history.jsonl");

    private static State Initial => SessionTransitions.Start(new("run", "test"), "project", "model", "snapshot");

    private static State Observe(State state, string id)
    {
        var call = new Call("read") { ProviderCallId = id };

        var op = new Operation(id, ToolEffect.Inspect, null, id, "Read");

        state = SessionTransitions.Apply(state, new ActionBegan(call, op, "read", 1));

        var item = new Evidence(0, call.Name, op.Effect, null, ToolResultCode.Success, null, "file", DateTimeOffset.UtcNow)
        {
            Invocation = call,
            ProviderCallId = id,
            OperationId = id,
            Capability = op.Capability,
            Discoveries = ["found"],
            Matches = [new("a", 1, "line")],
            ResultText = "line\n茶"
        };

        var action = new Message("assistant", "read") { Invocation = call };

        var result = new Message("user", item.ResultText) { Receipt = new(call.Name, item.Result, item.OutputReference) };

        var observed = SessionTransitions.Apply(state, new ActionObserved(item, action, result, [], 1, "", false));

        return observed;
    }

    private async Task<State> WriteHistory()
    {
        var store = Store;

        await using var lease = await store.LeaseAsync("run", default);

        Assert.Null(await store.LoadAsync("run", default));

        await store.SaveAsync(Initial, default);

        var state = Observe(Observe(Initial, "one"), "two");

        await store.SaveAsync(state, default);

        var latest = Observe(state, "three");

        await store.SaveAsync(latest, default);

        return latest;
    }

    [Fact]
    public async Task OnlyNewSuffixesAreWrittenAndRehydratedExactly()
    {
        var expected = await WriteHistory();

        var root = JsonNode.Parse(File.ReadAllBytes(Checkpoint))!;

        Assert.Equal("agentharness-run-v4", (string?)root["format"]);

        string[] omitted = ["history", "evidence", "recoveries", "allowedRecovery", "canResume", "isClosed", "requiresWorkspaceReview"];

        Assert.All(omitted, name => Assert.False(root["state"]!.AsObject().ContainsKey(name)));

        var lines = File.ReadAllLines(History);

        Assert.Equal(2, lines.Length);

        Assert.DoesNotContain("one", lines[1]);

        var bytes = ReadHistory();

        Assert.Equal(bytes.LongLength, (long)root["committedHistoryBytes"]!);

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), (string?)root["historySha256"]);

        Assert.Equal((byte)'\n', bytes[^1]);

        var loaded = await Store.LoadAsync("run", default);

        Assert.Equal(JsonSerializer.Serialize(expected, Protocol.Wire.Checkpoints), JsonSerializer.Serialize(loaded, Protocol.Wire.Checkpoints));
    }

    [Theory]
    [InlineData("committedHistoryBytes")]
    [InlineData("historySha256")]
    [InlineData("history")]
    [InlineData("evidence")]
    [InlineData("recoveries")]
    public async Task RejectsMissingCommitDataAndInlineArrays(string field)
    {
        await WriteHistory();

        var root = JsonNode.Parse(File.ReadAllBytes(Checkpoint))!.AsObject();

        if (!root.Remove(field))
        {
            root["state"]![field] = new JsonArray();
        }

        File.WriteAllText(Checkpoint, root.ToJsonString());

        await AssertRejected();
    }

    [Theory]
    [InlineData("partial")]
    [InlineData("edit")]
    [InlineData("reorder")]
    [InlineData("missing")]
    [InlineData("missingCheckpoint")]
    [InlineData("noLF")]
    [InlineData("noArrays")]
    [InlineData("utf8")]
    public async Task CorruptFilesAreRejectedWithoutRepair(string fault)
    {
        await WriteHistory();

        var data = File.ReadAllText(History);

        if (fault == "missing")
        {
            File.Delete(History);
        }
        else if (fault == "missingCheckpoint")
        {
            File.Delete(Checkpoint);
        }
        else
        {
            Corrupt(fault, data);
        }

        await AssertRejected();
    }

    private void Corrupt(string fault, string data)
    {
        var content = fault switch
        {
            "partial" => data[..^5],
            "edit" => data.Replace("line", "lime"),
            "reorder" => string.Join('\n', File.ReadAllLines(History).Reverse()) + "\n",
            "noArrays" => "{\"revision\":1}\n",
            "noLF" => data.TrimEnd('\n'),
            _ => data
        };

        var bytes = Encoding.UTF8.GetBytes(content);

        if (fault == "utf8")
        {
            bytes[content.IndexOf("line", StringComparison.Ordinal)] = 255;
        }

        File.WriteAllBytes(History, bytes);

        if (fault is "partial" or "edit")
        {
            return;
        }

        var root = JsonNode.Parse(File.ReadAllBytes(Checkpoint))!;

        root["committedHistoryBytes"] = bytes.LongLength;

        root["historySha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes));

        File.WriteAllText(Checkpoint, root.ToJsonString());
    }

    private async Task AssertRejected()
    {
        var history = Contents(History);

        var checkpoint = Contents(Checkpoint);

        await Assert.ThrowsAsync<InvalidDataException>(() => Store.LoadAsync("run", default).AsTask());

        await Assert.ThrowsAsync<InvalidDataException>(() => Store.InspectAsync("run", default).AsTask());

        Assert.Equal(history, Contents(History));

        Assert.Equal(checkpoint, Contents(Checkpoint));
    }

    private byte[] ReadHistory()
    {
        using var stream = File.Open(History, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        var data = new byte[stream.Length];

        stream.ReadExactly(data);

        return data;
    }

    private static byte[]? Contents(string file)
    {
        if (File.Exists(file))
        {
            var data = File.ReadAllBytes(file);

            return data;
        }

        return null;
    }

    [Fact]
    public async Task RejectsUnleasedUnloadedAndConflictingSaves()
    {
        var store = Store;

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(Initial, default).AsTask());

        await using var lease = await store.LeaseAsync("run", default);

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(Initial, default).AsTask());

        await store.LoadAsync("run", default);

        var first = Observe(Initial, "first");

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(first, default).AsTask());

        await store.SaveAsync(Initial, default);

        await store.SaveAsync(first, default);

        var history = ReadHistory();

        var changed = first with
        {
            Answer = "changed"
        };

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(changed, default).AsTask());

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(Initial, default).AsTask());

        var divergent = Observe(Observe(Initial, "different"), "second");

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(divergent, default).AsTask());

        await store.SaveAsync(first, default);

        Assert.Equal(history, ReadHistory());
    }

    [Fact]
    public async Task CancelledPreparationAllowsMetadataOnlyFinalSave()
    {
        await WriteHistory();

        var store = Store;

        await using var lease = await store.LeaseAsync("run", default);

        var state = await store.LoadAsync("run", default);

        var before = ReadHistory();

        var finished = SessionTransitions.Apply(state!, new RunFinished(Reason.Cancelled, 0));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(finished, new(true)).AsTask());

        await store.SaveAsync(finished, default);

        Assert.Equal(before, ReadHistory());

        Assert.Equal(Reason.Cancelled, (await store.InspectAsync("run", default)).Stop);
    }

    [Fact]
    public async Task EmptyHistoryMarkerPreventsReuseAfterCheckpointLoss()
    {
        Store.Folder("run");

        File.WriteAllBytes(History, []);

        await AssertRejected();
    }

    [Fact]
    public async Task WriteLeaseBelongsToExactlyOneLoadedSession()
    {
        var store = Store;

        await using (await store.LeaseAsync("different", default))
        {
            await store.LoadAsync("different", default);

            await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(Initial, default).AsTask());

            await Assert.ThrowsAsync<IOException>(() => store.LeaseAsync("run", default).AsTask());
        }

        await using var lease = await store.LeaseAsync("run", default);

        await store.LoadAsync("run", default);

        await store.SaveAsync(Initial, default);

        Assert.Empty(ReadHistory());

        await store.LoadAsync("run", default);

        await store.SaveAsync(Observe(Initial, "ok"), default);

        Assert.Single((await store.LoadAsync("run", default))!.Evidence);
    }

    [Fact]
    public async Task MalformedAdditionsCannotPoisonTheWriter()
    {
        var store = Store;

        await using var lease = await store.LeaseAsync("run", default);

        await store.LoadAsync("run", default);

        var start = Initial;

        await store.SaveAsync(start, default);

        var badPair = start with
        {
            Revision = 1,
            History = [new("user", "unpaired")]
        };

        var badDecision = start with
        {
            Revision = 1,
            Recoveries = [null!]
        };

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(badPair, default).AsTask());

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(badDecision, default).AsTask());

        Assert.Empty(ReadHistory());

        await store.SaveAsync(Observe(start, "ok"), default);

        var copy = await store.LoadAsync("run", default);

        await store.SaveAsync(copy!, default);

        Assert.Single(copy!.Evidence);
    }

    [Theory]
    [InlineData("metrics")]
    [InlineData("request")]
    public async Task NullRequiredStateIsRejected(string name)
    {
        await WriteHistory();

        var json = JsonNode.Parse(File.ReadAllBytes(Checkpoint))!;

        json["state"]![name] = null;

        File.WriteAllText(Checkpoint, json.ToJsonString());

        await AssertRejected();
    }

    [Fact]
    public async Task UnchangedReloadIsIdempotentButMutablePlanCannotBypassRevision()
    {
        var store = Store;

        await using var lease = await store.LeaseAsync("run", default);

        await store.LoadAsync("run", default);

        var state = Initial with
        {
            Plan = new(["original"])
        };

        await store.SaveAsync(state, default);

        var copy = await store.LoadAsync("run", default);

        await store.SaveAsync(copy!, default);

        state.Plan.Items[0] = "changed";

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(state, default).AsTask());

        Assert.Equal("original", (await store.InspectAsync("run", default)).Plan!.Items[0]);
    }

    [Fact]
    public async Task FailedReplacementAfterAppendRequiresFreshLease()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var store = Store;

        await using (await store.LeaseAsync("run", default))
        {
            await store.LoadAsync("run", default);

            await store.SaveAsync(Initial, default);

            using var locked = File.Open(Checkpoint, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            var update = Observe(Initial, "abandoned");

            var error = await Record.ExceptionAsync(() => store.SaveAsync(update, default).AsTask());

            Assert.True(error is IOException or UnauthorizedAccessException);

            Assert.NotEmpty(ReadHistory());

            await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(update, default).AsTask());

            Assert.Equal(0, (await store.InspectAsync("run", default)).Revision);
        }

        await using (await store.LeaseAsync("run", default))
        {
            var current = await store.LoadAsync("run", default);

            await store.SaveAsync(Observe(current!, "committed"), default);
        }

        Assert.DoesNotContain("abandoned", File.ReadAllText(History));

        Assert.Equal("committed", Assert.Single((await Store.LoadAsync("run", default))!.Evidence).OperationId);
    }

    [Fact]
    public async Task LongRecordAndNextRecordSurviveReopenAndExactRetry()
    {
        var store = Store;

        await using var lease = await store.LeaseAsync("run", default);

        await store.LoadAsync("run", default);

        await store.SaveAsync(Initial, default);

        var large = Observe(Initial, new string('x', 100000));

        await store.SaveAsync(large, default);

        await store.SaveAsync(Observe(large, "next"), default);

        var reloaded = await store.LoadAsync("run", default);

        Assert.Equal(large.History[0], reloaded!.History[0]);

        Assert.Equal("next", reloaded.Evidence[1].OperationId);

        await store.SaveAsync(reloaded, default);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("original")]
    public async Task RecoveryDecisionIdsMustBePresentAndUnique(string? id)
    {
        var store = Store;

        await using var lease = await store.LeaseAsync("run", default);

        await store.LoadAsync("run", default);

        var initial = Initial;

        await store.SaveAsync(initial, default);

        var decision = new RecoveryDecision(RecoveryAction.Extend, Turns: 1).For(initial, "original");

        var first = SessionTransitions.Apply(initial, new RecoveryRequested(decision, DateTimeOffset.UtcNow));

        await store.SaveAsync(first, default);

        var conflicting = decision with
        {
            DecisionId = id,
            ExpectedRevision = first.Revision,
            Turns = 2
        };

        var invalid = first with
        {
            Revision = first.Revision + 1,
            Recoveries = first.Recoveries.Add(conflicting)
        };

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(invalid, default).AsTask());

        Assert.Throws<InvalidDataException>(() => SessionTransitions.Restore(invalid, [], [], invalid.Recoveries));

        Assert.Equal(decision, Assert.Single((await store.LoadAsync("run", default))!.Recoveries));
    }

    [Theory]
    [InlineData("pendingOperation", "id", false)]
    [InlineData("pendingOperation", "id", true)]
    [InlineData("pendingOperation", "effect", false)]
    [InlineData("pending", "name", false)]
    [InlineData("request", "objective", false)]
    public async Task MissingIntentFieldsCannotAuthorizeRecovery(string section, string field, bool blank)
    {
        var store = Store;

        await using (await store.LeaseAsync("run", default))
        {
            await store.LoadAsync("run", default);

            await store.SaveAsync(Initial, default);

            var intent = new Operation("operation", ToolEffect.Write, "project", null, "edit");

            var pending = SessionTransitions.Apply(Initial, new ActionBegan(new("edit"), intent, "edit", 1));

            await store.SaveAsync(pending, default);
        }

        var root = JsonNode.Parse(File.ReadAllBytes(Checkpoint))!;

        var target = root["state"]![section]!.AsObject();

        Assert.True(target.Remove(field));

        if (blank)
        {
            target[field] = " ";
        }

        File.WriteAllText(Checkpoint, root.ToJsonString());

        await AssertRejected();
    }

    public void Dispose() => _root.Delete(true);
}
