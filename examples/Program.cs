using AgentHarness.Composition;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using System.Runtime.CompilerServices;

var root = Directory.CreateTempSubdirectory("AgentHarness-sample-");
var workspace = root.CreateSubdirectory("workspace").FullName;
var home = root.CreateSubdirectory("private").FullName;
var limits = new Limits(Turns: 3);
var factory = new RuntimeFactory(new(workspace, home, new(Profile.ReadOnly), limits, []));
var id = Guid.NewGuid().ToString("N");
await File.WriteAllTextAsync(Path.Combine(workspace, "sample.txt"), "Juniper914");
await using var session = await factory.ComposeAsync(id, new SampleProvider(), default);
var result = await session.Runner.RunAsync(new Request(id, "Read sample.txt", limits));

if (result.Outcome != TaskOutcome.Unverified || result.Evidence.Length != 1 || result.Answer != "Juniper914")
{
    throw new InvalidOperationException("The packaged runtime did not return the recorded file value.");
}

var restored = await session.InspectAsync(id, default)
    ?? throw new InvalidOperationException("The saved session is missing.");

if (restored.History.Length != 2 ||
    restored.History[0].Invocation is not { Name: BuiltinToolNames.ReadFile, ProviderCallId: "sample-read" } ||
    restored.History[1].Receipt is not { Name: BuiltinToolNames.ReadFile, Code: ToolResultCode.Success } ||
    restored.Evidence.Single().OperationId != result.Evidence[0].OperationId)
{
    throw new InvalidOperationException("The saved read and its receipt did not round-trip.");
}

var saved = await new SessionArchive(home).InspectAsync(id);
if (saved.CanResume || saved.Outcome != result.Outcome || saved.Revision != restored.Revision)
{
    throw new InvalidOperationException("The completed read should be closed.");
}

Console.WriteLine($"{result.Answer} ({result.Outcome})");

sealed class SampleProvider : IModelProvider
{
    public Capabilities Capabilities { get; } = new("offline");

    public async IAsyncEnumerable<Delta> StreamAsync(ModelInput input,
        [EnumeratorCancellation] CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await Task.Yield();

        if (input.Messages.Any(message =>
            message.Receipt is { Name: BuiltinToolNames.ReadFile, Code: ToolResultCode.Success } &&
            message.Text.Contains("Juniper914", StringComparison.Ordinal)))
        {
            yield return new Delta("Juniper914");
            yield break;
        }

        var read = new Call(BuiltinToolNames.ReadFile, """{"path":"sample.txt"}""") { ProviderCallId = "sample-read" };
        yield return new Delta(Call: read);
    }
}
