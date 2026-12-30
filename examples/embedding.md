# Embed the runtime

Reference AgentHarness.Composition, AgentHarness.Ports and AgentHarness.Domain at version `0.3.0` in a .NET 10 console application. Copy [Program.cs](Program.cs) into the application and run `dotnet run`.

The example uses an offline model provider and a temporary read-only workspace. It asks for one file, checks that the tool result reached the model, then prints `Juniper914 (Unverified)`. The host supplied no verification requirements. The package smoke test compiles and runs this same example.

For Ollama, replace the example provider with a configured connection. Use a model installed on your local server.

```csharp
using var http = new HttpClient();
var connection = new ProviderConnection(home, "ollama", "http://localhost:11434", "qwen3:8b", null);
var provider = connection.Connect(http, new Capabilities(connection.Model), think: false);
await using var session = await factory.ComposeAsync(id, provider, default);
```

Pass a cancellation token to the runner. To display progress, supply an IExecutionObserver when composing the session. The private diagnostic trace is written independently. Keep state outside the model workspace and protect it because the resumable checkpoint contains message history.

Inspect a saved session with `await new SessionArchive(home).InspectAsync(id)`. Show its revision, pending operation, allowed recovery choices and workspace review requirement. After an operator decides, set `ExpectedRevision`, `OperationId` and a unique `DecisionId` on the `RecoveryDecision` passed to `session.Runner.RecoverAsync`. Persist that ID with the original decision for harmless resubmission. If you have the actual inspected state, `decision.For(state, decisionId)` binds the same fields.

Use `State.Evidence` for observed actions and `State.Outcome` for assessment. Render the user's messages and tool text as untrusted data. The runtime reserves each provider attempt before dispatch. Missing usage is estimated. See [session recovery](../docs/lightweight-task-plans.md) before reopening older sessions.
