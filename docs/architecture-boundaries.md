# Architecture boundaries

AgentHarness has two inner dependency paths. Application uses Ports and Domain. Ports uses Domain. Domain has no project dependencies. The build rejects external runtime packages in all three.

| Assembly | Responsibility |
| --- | --- |
| Domain | Requests, execution state, evidence, outcomes and recovery decisions |
| Ports | Inbound use cases and outbound contracts for models, tools, storage, diagnostics and the model protocol |
| Application | Session leases, orchestration, port calls, durable checkpoints and observer delivery |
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

## Session decisions

`SessionTransitions.Apply` checks each typed fact and produces a new revision. Read `State.AllowedRecovery` and `RequiresWorkspaceReview` for the operator's choices. The application saves an intent under the session lease before dispatch. A single checkpoint commits the receipt, evidence, metrics and task snapshot pointer before completion events. Treat observer events as transient. Use the operation ID to join receipts and events. Provider call IDs are separate.

The host sets tool capabilities, effects, resource arguments, batching and approval. Expose permitted discovery on the first turn, including before planning. Check permissions again at dispatch. A renamed independent inspection can opt into batching. Unknown tools get no such privilege. Use typed reminders for guidance and keep operator reports and tool output in data messages.

Each physical model attempt reserves its input, output and price before transport. A response settles that reservation. Retries and text fallback consume their own allowance. Without reported usage, the estimate can differ from provider billing. A lost response retains the conservative reservation. The host can tighten saved limits on resume. Explicit extensions survive an unchanged host configuration.

## Studio

The WinUI project owns windows, controls, dispatch and dialogs. Workspace owns view models and their service interfaces. StudioAdapters provides persistence, attachments, provider settings and the runtime host. Chat owns conversations, presentation data and approval state. The view models have no reference to WinUI. WorkspaceComposition supplies collaborators by constructor. XAML backing classes are the only handwritten partial classes.

## Verification

Run `dotnet test -c Release -m:1` in each repository. The reference rules in Directory.Build.targets apply to project and package references. Runtime assembly tests check that Domain, Ports and Application do not reference System.Text.Json or Protocol. Source tests enforce namespace layout and restrict concrete adapter construction. DotNetStyle is a private build dependency.

The analyzer reports ARH001 for replacing session state outside the domain transition code and ARH002 for routing generic execution by built-in tool names. Keep planning and prompt mapping explicit. Add a passing and failing compilable fixture when changing a rule. Update the package and assembly allowlists for new projects. Run the [coordinated release checks](release-verification.md) before publishing.

Use the current checkpoint and project formats. Unsupported files must be rejected without rewriting the originals. A tool that may have changed resources before failing stays pending until the operator resolves the outcome.
