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

Console.WriteLine($"{result.Answer} ({result.Outcome})");

sealed class SampleProvider : IModelProvider
{
    public Capabilities Capabilities { get; } = new("offline");

    public async IAsyncEnumerable<Delta> StreamAsync(ModelInput input,
        [EnumeratorCancellation] CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await Task.Yield();

        if (input.Messages.Any(message => message.Text.Contains("Juniper914", StringComparison.Ordinal)))
        {
            yield return new Delta("Juniper914");
            yield break;
        }

        yield return new Delta(Call: new Call(BuiltinToolNames.ReadFile, """{"path":"sample.txt"}"""));
    }
}
