using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Domain;
using System.Diagnostics;

var root = Directory.CreateTempSubdirectory("AgentHarness-Measurement-");
try
{
    await Measure(2, false);
    foreach (int actions in new[] { 10, 100, 500, 1000 })
    {
        await Measure(actions, true);
    }

    if (!args.Contains("--checkpoints-only")) await MeasureInputs(root.CreateSubdirectory("inputs"));
}
finally
{
    root.Delete(true);
}

async Task Measure(int actions, bool report)
{
    string id = $"run-{actions}";
    string payload = new('x', 1024);
    var store = new Sessions(root.FullName, id);
    string checkpoint = Path.Combine(store.Folder(id), "checkpoint.json");
    var state = SessionTransitions.Start(new(id, "benchmark"), "", "offline", null);
    string history = Path.Combine(store.Folder(id), "history.jsonl");
    long bytes = 0;
    long appended = 0;
    var durations = new List<double>();

    async Task Save()
    {
        long start = Stopwatch.GetTimestamp();
        await store.SaveAsync(state, default);
        durations.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        long length = File.Exists(history) ? new FileInfo(history).Length : 0;
        bytes += new FileInfo(checkpoint).Length + length - appended;
        appended = length;
    }

    await using (await store.LeaseAsync(id, default))
    {
        if (await store.LoadAsync(id, default) != null) throw new IOException("Expected empty session");
        await Save();
        for (int i = 0; i < actions; i++)
        {
            var call = new Call("read", $"{{\"path\":\"{i:D4}\"}}");
            var operation = new Operation(i.ToString("D4"), ToolEffect.Inspect, null, null, "Read");
            state = SessionTransitions.Apply(state, new ActionBegan(call, operation, call.Arguments, 1));
            await Save();
            var item = new Evidence(0, call.Name, operation.Effect, null, ToolResultCode.Success, null, null, DateTimeOffset.UnixEpoch)
            {
                Invocation = call, OperationId = operation.Id, Capability = operation.Capability, ResultText = payload
            };
            var message = new Message("assistant", call.Arguments) { Invocation = call };
            var receipt = new Message("user", payload) { Receipt = new("read", ToolResultCode.Success) };
            state = SessionTransitions.Apply(state, new ActionObserved(item, message, receipt, [], 0, "", false));
            await Save();
        }
    }

    long reopen = Stopwatch.GetTimestamp();
    var saved = await new Sessions(root.FullName, id).LoadAsync(id, default);
    double elapsed = Stopwatch.GetElapsedTime(reopen).TotalMilliseconds;
    if (saved?.Evidence.Length != actions || saved.History.Length != actions * 2) throw new IOException("Incomplete checkpoint");
    if (!report) return;

    durations.Sort();
    using var process = Process.GetCurrentProcess();
    Console.WriteLine($"{actions} actions | {bytes:N0} bytes written | final {new FileInfo(checkpoint).Length + appended:N0} bytes | reopen {elapsed:F2} ms | mean {durations.Average():F2} ms | " +
        $"p95 {durations[(int)Math.Ceiling(durations.Count * .95) - 1]:F2} ms | process peak {process.PeakWorkingSet64 / 1048576d:F1} MiB");
}

static async Task MeasureInputs(DirectoryInfo inputs)
{
    var buffer = new byte[10_240];
    new Random(42).NextBytes(buffer);
    for (int i = 0; i < 100; i++)
    {
        var directory = inputs.CreateSubdirectory($"folder-{i}");
        for (int j = 0; j < 100; j++)
        {
            File.WriteAllBytes(Path.Combine(directory.FullName, $"{j}.txt"), buffer);
        }
    }

    var guard = new ProjectWorkspace(inputs.FullName);
    for (int i = 0; i < 5; i++)
    {
        long start = Stopwatch.GetTimestamp();
        var result = await guard.ObserveAsync(default);
        if (result == null) throw new IOException("Incomplete project observation");
        Console.WriteLine($"10,000 files | 102,400,000 bytes | scan {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2} ms");
    }
}
