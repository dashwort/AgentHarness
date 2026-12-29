# Embed the runtime

Reference AgentHarness.Composition, AgentHarness.Ports and AgentHarness.Domain at the same version in a .NET 10 console application. Copy [Program.cs](Program.cs) into the application and run `dotnet run`.

The example uses an offline model provider and a temporary read-only workspace. It asks for one file, checks that the tool result reached the model, then prints `Juniper914 (Unverified)`. The host supplied no verification requirements. The package smoke test compiles and runs this same example.

For Ollama, replace the example provider with a configured connection. Use a model installed on your local server.

```csharp
using var http = new HttpClient();
var connection = new ProviderConnection(home, "ollama", "http://localhost:11434", "qwen3:8b", null);
var provider = connection.Connect(http, new Capabilities(connection.Model), think: false);
await using var session = await factory.ComposeAsync(id, provider, default);
```

Pass a cancellation token to the runner. To display progress, supply an IExecutionObserver when composing the session. The private diagnostic trace is written independently. Keep state outside the model workspace and protect it because the resumable checkpoint contains message history.
