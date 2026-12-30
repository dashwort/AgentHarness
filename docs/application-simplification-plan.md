# Simplifying the Application layer

**Historical record for runtime 0.4.0.** For current persistence see the [v4 storage design](checkpoint-history-plan.md).

Implemented from baseline `d4370d8`. The four sections below record the design and acceptance criteria. The seven assemblies and their dependency direction remain intact.

- Dispatch selects the executable calls, reuses prepared inspection keys and saves one decision for each outcome. A hidden or unknown tool cannot acquire a project lease. Registered tools with unknown effects still require one.
- Composition constructs the runner directly. The session owns its trace. Host objects keep their existing lifetime.
- Application budgets each physical provider request, including fallback. Native replay uses the saved call and receipt.
- The only checkpoint format is `agentharness-run-v3`. The CLI, Studio and Evaluation consume the same runtime. Keep older versions with their own files for rollback.

**Pre-release policy.** Break an API, namespace, CLI command or persisted format when doing so removes duplicate logic or gives a responsibility one clear owner. Change all affected callers in the same coordinated change. Delete superseded paths instead of adding forwarding overloads, aliases, compatibility flags, dual readers or migration code. Keep existing user data untouched.

## Decisions after review

| Decision | Rationale |
|---|---|
| Keep [SessionCheckpoint](../src/AgentHarness.Application/SessionCheckpoint.cs) and [SessionEvents](../src/AgentHarness.Application/SessionEvents.cs) separate | A failed save must reach the caller. A failed notification increments a counter and execution continues. Merging saves four constructor arguments but gives `ToolHistory` and `ToolInvocation` unnecessary access to event delivery. |
| Keep [LoopDetector](../src/AgentHarness.Application/LoopDetector.cs) | Replacing it with the tool registry would leave seven dispatcher dependencies. Remove the duplicate work in the call path instead. |
| Organize types by responsibility | Move public types when it makes the execution path easier to navigate. Update namespaces and imports together, following the [namespace tests](../tests/AgentHarness.Enforcement.Tests/NamespaceLayoutTests.cs). Skip a standalone folder reshuffle. |
| Use direct constructor injection in Composition | Three registrations can be expressed directly. The factory takes responsibility for trace ownership until it returns a session. |
| Give Application sole ownership of retries and fallback | The transport reports the outcome of one attempt. The runner decides whether another attempt is allowed and accounts for its usage. |
| Support one checkpoint format | Current sessions need inspection and recovery. Carrying a legacy reader and copy operation through Domain, Adapters, Composition and CLI adds an extra path to maintain. |

The [session reliability plan](session-reliability-plan.md) covers workspace locking, output limits, session closure and storage measurements. The PR numbers below identify work areas in this coordinated change.

## PR 1 — Calculate each action key and stop decision once

**Goal.** A developer can follow the selected calls, saved intent, effect, saved outcome and notifications in [ActionDispatcher](../src/AgentHarness.Application/ActionDispatcher.cs).

1. Select the executable calls before preparing keys. An unsafe batch runs only its first call. Keep the reminder to request the rest separately. Use the visible registrations for grouping and effect classification. Unavailable names produce local validation errors.
2. For inspections, prepare keys once for the executable batch in `RunCalls`. Pass those keys to `LoopDetector.RepeatedReads` and reuse the matching key in `RunAction`. Remove the detector's protocol dependency once unused. Preserve the existing action-limit check before computing a non-inspection key. Keep keys local to the batch. [JsonModelProtocol.ActionKey](../src/AgentHarness.Protocol/JsonModelProtocol.cs) parses and sorts JSON, so doing this twice wastes work. Retain the original call and provider ID in evidence.
3. Have `ExecuteAndRecord` return `Task<Reason?>`. For a known result, record the observation, decide once whether to stop, save, notify and return that decision. Remove the second `ReviewResult` in `RunAction`. Preserve the distinct paths for a refusal and an explicit plan blocker.
4. For an uncertain result, save the pending operation and detail, emit the error event and return `AmbiguousAction`. Leave finalization with [ExecutionLoop](../src/AgentHarness.Application/ExecutionLoop.cs). Preserve the non-cancellable save after an effect. Keep [RepeatPolicy](../src/AgentHarness.Domain/RepeatPolicy.cs) in Domain and approval in the adapter.

### Acceptance tests

Start with [RunnerStore](../tests/AgentHarness.Tests/Runtime/RunnerStore.cs), [RunnerCounter](../tests/AgentHarness.Tests/Runtime/RunnerCounter.cs) and [PlanObserver](../tests/AgentHarness.Tests/Runtime/PlanObserver.cs). Extend them only where coverage is missing. Inject write failures by checkpoint contents, before replacing the last saved state. Compare operation IDs within each run.

| Scenario | Required observation |
|---|---|
| Successful call | Pending intent is saved before the handler runs. Evidence is saved before result or plan notifications. The operation ID agrees throughout. |
| Failed intent save | The error reaches the caller. No handler runs. |
| Failed result save after an effect | The error reaches the caller. No success event fires. A fresh runner loading the last saved intent sees a pending operation. Resume leaves the effect count at one. |
| Refusal or explicit blocker | [Recording a refusal](../src/AgentHarness.Domain/SessionTransitions.cs) can set the stop immediately. Without a plan expect `ActionDenied`, with a plan expect `PlanBlocked`. An explicit `block_plan` can set a blocker while the action is pending. Commit the cleared pending state and stop together. Restart must not reprompt. |
| Grouping and repetition | Independent reads stop on failure. Mixed batches and aliases use only the executable prefix. Changed results permit progress. Equivalent JSON and fresh provider IDs cannot reset repeat limits. |
| Cancellation or timeout | Preserve known results on cancellation. An uncertain effect stays pending across restart without automatic replay. |

Reuse [RegistrationTests](../tests/AgentHarness.Tests/Runtime/RegistrationTests.cs), [GroupedRunnerTests](../tests/AgentHarness.Tests/Runtime/GroupedRunnerTests.cs), [TaskPlanIntegrationTests](../tests/AgentHarness.Tests/Runtime/TaskPlanIntegrationTests.cs) and [RecoveryRegressionTests](../tests/AgentHarness.Tests/Runtime/RecoveryRegressionTests.cs). Verify key reuse by inspecting the call path. Avoid tests tied to private helper counts.

## PR 2 — Make runtime ownership explicit

In [RuntimeFactory.ComposeAsync](../src/AgentHarness.Composition/RuntimeFactory.cs), finish discovery, context creation and host decoration before starting [SessionTrace](../src/AgentHarness.Adapters/SessionStorage/SessionTrace.cs). Then construct `SessionObservers` and `AgentRunner` directly. Keep the decorated tools, effective limits, optional client observer and private trace.

- Until construction succeeds, the factory owns the trace. On failure after creation, await its disposal and propagate the error.
- Pass the trace into the existing `IAsyncDisposable` lifetime parameter of [RuntimeSession](../src/AgentHarness.Composition/RuntimeSession.cs). On success the session owns it. The caller retains ownership of the model, HTTP client and external observer.
- Remove the unused DI package reference from [Composition](../src/AgentHarness.Composition/AgentHarness.Composition.csproj). Inspect the packed `.nuspec` for any remaining direct dependency. Host applications can still use their own containers.

### Acceptance tests

Extend [ObserverIsolationTests](../tests/AgentHarness.Tests/Runtime/ObserverIsolationTests.cs). Run two sessions from one factory. Disposing one must flush its final event while the other continues writing to its own trace. Check client delivery, private metadata, caller-owned disposables and a throwing observer. Failures must count as dropped notifications without repeating model or tool calls. Check the saved count after a failed final notification and again after resume of an interrupted run.

A throwing decorator tests failure **before** trace creation. Review the cleanup path after creation separately. Do not add a public test hook just to force a constructor failure. Run the packaged [embedding sample](../examples/Program.cs) through [workspace verification](../scripts/verify-workspace.ps1) with matching sibling checkouts.

## PR 3 — Require one provider attempt per call

1. Make one physical generation attempt per `StreamAsync` enumeration the [provider contract](../src/AgentHarness.Ports/Outbound/IModelProvider.cs). Delete `ModelInput.SingleAttempt`, the assignment in [ModelInteraction](../src/AgentHarness.Application/ModelInteraction.cs) and the alternate `StandaloneRequest` loop in [HttpModel](../src/AgentHarness.Adapters/Models/HttpModel.cs). Remove the unused usage aggregation helper.
2. Retain the existing typed `TextFallback` signal. The adapter recognizes an eligible empty native response. Application admits, reserves and settles each request, including an explicit text-mode request. Keep provider-specific wire formats in Adapters. Direct adapter callers that need automatic fallback must use the runner.
3. Split the [direct fallback test](../tests/AgentHarness.Tests/Models/ModelTests.cs) into an adapter test for one request and a runner test for both requests. Preserve assertions about the second request's tool schema, message roles and reduced output allowance. Update [model budget guidance](model-budgets.md).

**Pass when** one adapter call sends at most one generation request. An eligible empty response produces one fallback signal. The runner sends the second request only with sufficient budget, charges both attempts and never falls back twice. Verify rejection, interruption and retries with [AttemptBudgetTests](../tests/AgentHarness.Tests/Models/AttemptBudgetTests.cs) and [AttemptSettlementTests](../tests/AgentHarness.Tests/Models/AttemptSettlementTests.cs).

## PR 4 — Remove legacy checkpoint handling

1. Delete `migrate` and `--to` from CLI parsing, help and routing. Remove `CopyAsync` from [SessionArchive](../src/AgentHarness.Composition/SessionArchive.cs) and [Sessions](../src/AgentHarness.Adapters/SessionStorage/Sessions.cs), and remove `SessionTransitions.CopyLegacy`. Update the [recovery guide](lightweight-task-plans.md) and README.
2. Use one validated reader for current-format inspection and loading. Keep offline inspection independent of model creation and write leases. Reject unsupported tags before deserializing state. Typed replay and the revised closure and verification rules require the new v3 tag.
3. Replace legacy copy expectations in [SessionArchiveTests](../tests/AgentHarness.Tests/Cli/SessionArchiveTests.cs) with current-format inspection, rejection of removed CLI options and preservation tests. Include old completed answers, old pending operations and unknown future formats.

**Pass when** current sessions inspect and recover under the normal rules. An unsupported checkpoint produces a clear error, remains byte-for-byte unchanged and triggers no copy, replay, cleanup or model call. Older builds can still read their own files.

## Verification and rollback

Capture retained behaviour before refactoring. For PRs 3 and 4, write failing tests for the new contracts first. Update affected CLI, Studio, Evaluation, examples, tests and documentation together. Search for stale names and old branches, then compile against the new packages. Run these commands from the runtime repository.

```powershell
dotnet build -c Release
dotnet test tests/AgentHarness.Tests -c Release --no-build --filter "FullyQualifiedName~AgentHarness.Tests.Runtime.|FullyQualifiedName~AgentHarness.Tests.Models.|FullyQualifiedName~AgentHarness.Tests.Cli."
dotnet test -c Release --no-build -m:1
```

For each PR, compare outcomes, evidence, budgets and recovery choices for retained scenarios. Record intentional breaks and their replacements in the architecture notes. Run [coordinated verification](release-verification.md) against matching package pins for affected consumers. Have an independent validator exercise the acceptance cases, then fix and retest any failures. Roll back a breaking change with its dependent callers and matching package versions. Preserve each build's session files.
