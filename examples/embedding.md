# Embed the runtime

Reference AgentHarness.Composition, AgentHarness.Ports and AgentHarness.Domain at version `0.5.0` in a .NET 10 console application. Copy [Program.cs](Program.cs) into the application and run `dotnet run`.

The example uses an offline model provider and a temporary read-only workspace. It reads one file, reloads the saved tool call, provider ID, receipt and evidence, checks the closed revision offline, then prints `Juniper914 (Unverified)`. The host supplied no verification requirements. The package smoke test compiles and runs this same example.

For Ollama, replace the example provider with a configured connection. Use a model installed on your local server.

```csharp
using var http = new HttpClient();
var connection = new ProviderConnection(home, "ollama", "http://localhost:11434", "qwen3:8b", null);
var provider = connection.Connect(http, new Capabilities(connection.Model), think: false);
await using var session = await factory.ComposeAsync(id, provider, default);
```

Pass a cancellation token to the runner. To display progress, supply an IExecutionObserver when composing the session. The session owns its diagnostic trace. Dispose the session with `await using`. The caller owns the provider, HTTP client and external observer. Keep the entire state folder private and outside the model workspace. Each run needs both `checkpoint.json` and `history.jsonl`. They can contain prompts, tool arguments and results.

Use `await session.InspectAsync(id, token)` for the full committed `State` after an attempt. It returns `null` for an absent session. A recovery decision can add evidence without adding messages. Match observations by operation ID and read typed message pairs in order.

For an offline summary without a model, use `await new SessionArchive(home).InspectAsync(id)`. Show its revision, saved plan, pending operation, allowed recovery choices and workspace review requirement. When `CanResume` is true, offer explicit continuation via `session.Runner.ResumeAsync(id)` after any required review. After an operator decides, set `ExpectedRevision`, `OperationId` and a unique `DecisionId` on the `RecoveryDecision` passed to `session.Runner.RecoverAsync`. Persist that ID with the original decision for harmless resubmission. If you have the actual inspected state, `decision.For(state, decisionId)` binds the same fields.

Use `State.Evidence` for observed actions and `State.Outcome` for assessment. Render the user's messages and tool text as untrusted data. Each `IModelProvider.StreamAsync` enumeration performs one generation attempt. The runner reserves each attempt before dispatch, estimates missing usage and handles retries and text fallback.

Set `Requirements = [new("dotnet test")]` in the `Request` initializer to require that exact command. A Project host must also enable commands and supply `RuntimeOptions.Confirm` for each approval. The sample stays read-only. See [session recovery](../docs/lightweight-task-plans.md) for the input scope and supported checkpoint format.
