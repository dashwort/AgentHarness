# Architecture boundaries

AgentHarness has two inner dependency paths. Application uses Ports and Domain. Ports uses Domain. Domain has no project dependencies. The build rejects external runtime packages in all three.

| Assembly | Responsibility |
| --- | --- |
| Domain | Requests, execution state, evidence, outcomes and recovery decisions |
| Ports | Inbound use cases and outbound contracts for models, tools, storage, diagnostics and the model protocol |
| Application | Session leases, execution budgets, planning, tool dispatch and context management |
| Protocol | JSON tool arguments, model text calls, command previews and checkpoint serialization |
| Adapters | Model transports, permissions, workspace I/O, session storage and skill discovery |
| Composition | Construct a session-scoped object graph from host configuration |
| Cli | Parse options, collect approval decisions and present results |

## Adding a capability

1. Write a failing behavior test. Keep the decision in Domain when it can be expressed using facts alone.
2. Define the smallest required contract in Ports. Inject it into the use case. Keep transport parsing and operating system calls in outer assemblies.
3. Implement the adapter. Authorize each action at the point of execution. Declare what it can change using ToolEffect. Unknown effects invalidate prior checks.
4. Wire the adapter in Composition. The CLI, Studio and Evaluation all use RuntimeFactory. Each RuntimeSession owns its diagnostic writer. Dispose it asynchronously to flush buffered metadata.
5. Test the production wiring and permission path. Changing a tool selection or model identity must prevent an unsafe resume.

## Studio

The WinUI project owns windows, controls, dispatch and dialogs. Workspace owns view models and their service interfaces. StudioAdapters provides persistence, attachments, provider settings and the runtime host. Chat owns conversations, presentation data and approval state. The view models have no reference to WinUI. WorkspaceComposition supplies collaborators by constructor. XAML backing classes are the only handwritten partial classes.

## Verification

Run `dotnet test -c Release -m:1` in each repository. The reference rules in Directory.Build.targets apply to project and package references. Runtime assembly tests check that Domain, Ports and Application do not reference System.Text.Json or Protocol. Source tests enforce namespace layout and restrict concrete adapter construction. DotNetStyle is a private build dependency.

Use the current checkpoint and project formats. Unsupported files must be rejected without rewriting the originals. A tool that may have changed resources before failing stays pending until the operator resolves the outcome.
