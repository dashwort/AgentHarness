# Embed the runtime

Reference AgentHarness.Core and AgentHarness.Adapters from a .NET 10 application. Choose an installed Ollama model. Use a workspace you control and a separate private state directory.

```csharp
using AgentHarness.Adapters.Models;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.Tools;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;

var workspace = Directory.CreateTempSubdirectory().FullName;
var sessions = new Sessions(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
var id = Guid.NewGuid().ToString("N");
var policy = new Policy(workspace, new(Profile.ReadOnly));
var tools = new Toolbox(workspace, new Skills([]), policy,
    session: sessions.Folder(id));
using var http = new HttpClient();
var server = new Uri("http://localhost:11434");
var provider = new HttpModel(http, new("qwen3:0.6b"), server, true);
IAgentRunner runner = new AgentRunner(provider, tools, tools, policy, sessions, new ContextManager(), sessions);
var state = await runner.RunAsync(new(id, "Say hello", new(Turns: 2)));
Console.WriteLine(state.Answer);
```

## Read a file directly

The ReadOnly policy permits file queries without a model.

```csharp
var direct = new Toolbox(workspace, new Skills([]), policy);
var listing = await direct.ExecuteAsync(new("list_directory", Wire.Encode(new { path = "." })), default);
Console.WriteLine(listing.Text);
```

The runner streams provider deltas through its observer. Supply a custom observer for live display, forwarding events to the session store when you want traces. Pass the caller's cancellation token to RunAsync or ResumeAsync. Implement IModelProvider to supply a streaming model, or pass HttpModel a reusable HttpClient. A custom registry provides tool descriptions and JSON schemas. Its executor receives the selected call after the runner checks the policy. Bridge calls must pass the same policy as direct calls.
