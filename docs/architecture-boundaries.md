# Architecture boundaries

AgentHarness has two inner dependency paths. Application uses Ports and Domain. Ports uses Domain. Domain has no project dependencies. The build rejects external runtime packages in all three.

| Assembly | Responsibility |
| --- | --- |
| Domain | Requests, execution state, evidence, outcomes and recovery decisions |
| Ports | Inbound use cases and outbound contracts for models, tools, storage, diagnostics and the model protocol |
| Application | Session leases, orchestration, port calls, durable checkpoints and observer delivery |
| Protocol | JSON tool arguments, model text calls, command previews and shared serializer settings |
| Adapters | Model transports, permissions, workspace I/O, checkpoint and history files, skill discovery |
| Composition | Construct a session-scoped object graph from host configuration |
| Cli | Parse options, collect approval decisions and present results |

## C# entry points

| Task | API |
| --- | --- |
| Create an isolated runner | [RuntimeFactory.ComposeAsync](../src/AgentHarness.Composition/RuntimeFactory.cs) builds the tools, applies the host decorator and starts a private trace. Use `await using` for the returned [RuntimeSession](../src/AgentHarness.Composition/RuntimeSession.cs). The caller owns the provider, HTTP client and external observer. |
| Start or continue work | [IAgentRunner](../src/AgentHarness.Ports/Inbound/IAgentRunner.cs) exposes `RunAsync`, `ResumeAsync` and `RecoverAsync`. Read [State](../src/AgentHarness.Domain/State.cs) for outcomes and the closure decision. |
| Read committed state | [RuntimeSession.InspectAsync](../src/AgentHarness.Composition/RuntimeSession.cs) reloads the full state, including typed messages, evidence and recovery decisions. |
| Inspect offline | [SessionArchive.InspectAsync](../src/AgentHarness.Composition/SessionArchive.cs) validates the saved run without a provider or writer lease. It returns a summary with the plan, revision, pending operation and allowed decisions. |
| Persist a session | [ISessionStore](../src/AgentHarness.Ports/Outbound/ISessionStore.cs) exposes `LeaseAsync`, `LoadAsync` and `SaveAsync`. The runner manages this sequence for hosts. |
| Supply a provider | [IModelProvider](../src/AgentHarness.Ports/Outbound/IModelProvider.cs) streams one attempt. Application owns retries and fallback. See [model budgets](model-budgets.md). |
| Protect and observe project inputs | [IWorkspaceGuard](../src/AgentHarness.Ports/Outbound/IWorkspaceGuard.cs) separates writer coordination and observations from [CompletionEvaluator](../src/AgentHarness.Domain/CompletionEvaluator.cs), which uses saved evidence only. |

See the [packaged C# example](../examples/embedding.md) and [verification scope](lightweight-task-plans.md#what-verification-observes).

## Adding a capability

1. Write a failing behavior test. Keep the decision in Domain when it can be expressed using facts alone.
2. Define the smallest required contract in Ports. Inject it into the use case. Keep transport parsing and operating system calls in outer assemblies.
3. Implement the adapter. Authorize each action at the point of execution. Declare what it can change using ToolEffect. Unknown effects invalidate prior checks.
4. Wire the adapter in Composition. The CLI, Studio and Evaluation all use RuntimeFactory. Each RuntimeSession owns its diagnostic writer. Dispose it asynchronously to flush buffered metadata.
5. Test the production wiring and permission path. Changing a tool selection or model identity must prevent an unsafe resume.

## Session decisions

`SessionTransitions.Apply` checks each typed fact and produces a new revision. Read `State.AllowedRecovery` and `RequiresWorkspaceReview` for the operator's choices. The application saves an intent under the session lease before dispatch. A single checkpoint commits the receipt, evidence, metrics and task snapshot pointer before completion events. Treat observer events as transient. Use the operation ID to join receipts and events. Provider call IDs are separate.

The dispatcher selects the executable calls first. It reuses each action key for repetition checks and intent, and computes the stop decision once. A save failure propagates to the caller. A failed notification increments the dropped-event count without repeating an effect. The project writer lease starts before a potentially mutating intent. A private task write requires no project lease.

The host sets tool capabilities, effects, resource arguments, batching and approval. Expose permitted discovery on the first turn, including before planning. Check permissions again at dispatch. A renamed independent inspection can opt into batching. An unavailable name cannot acquire a project lease. A real handler with unknown effects takes the conservative write path. The default toolbox accepts opted-in custom tools only in FullAccess and limits their effects to Inspect, Write or Unknown. Custom registrations cannot claim the execution role, private writes or planning controls. Use typed reminders for guidance and keep operator reports and tool output in data messages.

Each physical model attempt reserves its input, output and price before transport. A response settles that reservation. Retries and text fallback consume their own allowance. Without reported usage, the estimate can differ from provider billing. A lost response retains the conservative reservation. The host can tighten saved limits on resume. Explicit extensions survive an unchanged host configuration.

## Session storage

The [file adapter](../src/AgentHarness.Adapters/SessionStorage/Sessions.cs) allows one writer per store instance. Acquire the exclusive session lease, load that ID, then save sequentially under the same lease. Save a fresh session at revision zero with empty history, evidence and recoveries before starting work. Later updates must preserve the committed entries and advance the revision. Reopen and load under a new lease after a failed commit.

A save appends only new messages, evidence and recovery decisions to `history.jsonl`. The adapter flushes additions before atomically replacing `checkpoint.json`. The replacement commits the live state, byte count and SHA-256 of the selected history. Budget and pending-intent saves can update just the checkpoint. Each reader validates the committed bytes independently and ignores trailing data. [SessionTransitions.Restore](../src/AgentHarness.Domain/SessionTransitions.cs) attaches the three collections, validates the state and preserves its revision without replaying actions. File I/O and serialization stay in the adapter.

See [the v4 storage design](checkpoint-history-plan.md) for interruption cases and [the recovery guide](lightweight-task-plans.md#checkpoint-format) for backup and rollback.

## Studio

The WinUI project owns windows, controls, dispatch and dialogs. Workspace owns view models and their service interfaces. StudioAdapters provides persistence, attachments, provider settings and the runtime host. Chat owns conversations, presentation data and approval state. The view models have no reference to WinUI. WorkspaceComposition supplies collaborators by constructor. XAML backing classes are the only handwritten partial classes.

## Verification

Run `dotnet test -c Release -m:1` in each repository. The reference rules in Directory.Build.targets apply to project and package references. Runtime assembly tests check that Domain, Ports and Application do not reference System.Text.Json or Protocol. Source tests enforce namespace layout and restrict concrete adapter construction. DotNetStyle is a private build dependency.

The analyzer reports ARH001 for replacing session state outside the domain transition code and ARH002 for routing generic execution by built-in tool names. Keep planning and prompt mapping explicit. Add a passing and failing compilable fixture when changing a rule. Update the package and assembly allowlists for new projects. Run the [coordinated release checks](release-verification.md) before publishing.

Use the current checkpoint and project formats. Unsupported files must be rejected without rewriting the originals. A tool that may have changed resources before failing stays pending until the operator resolves the outcome.
