# Session reliability plan

**Historical record for runtime 0.4.0.** For current persistence see the [v4 storage design](checkpoint-history-plan.md).

Implemented from baseline `d4370d8`, following the [0.3.0 implementation record](architecture-implementation-plan.md). The sections below record the design, tests and measurements. See the [recovery guide](lightweight-task-plans.md) for current commands.

A missing or failed check leaves the session open. Resuming starts a fresh verification scope and preserves completed steps and budget usage. A direct reply cannot disable planning on the next attempt. Studio offers Resume only on the latest eligible reply and requests fresh Project approval for the command. Evaluation scores declared checks independently. Existing v1 and v2 checkpoints remain untouched and require the corresponding older runtime.

## Where work belongs

Keep **one private directory per run**. Studio starts a run per submitted turn. Resume reopens that run. The CLI generates a GUID by default and accepts an explicit ID. Use the existing layout in [RuntimeFactory](../src/AgentHarness.Composition/RuntimeFactory.cs) and [Sessions](../src/AgentHarness.Adapters/SessionStorage/Sessions.cs).

```text
<state home>/runs/<id>/
  checkpoint.json    authoritative plan, status, history and evidence
  lock               exclusive session lease
  trace.jsonl        diagnostic metadata
  <output-id>.txt    large tool output
  extensions/        private task files while work is active
  extensions.sha256  working copy fingerprint
  snapshots/         recovery copies of those files
```

Windows defaults are `%LOCALAPPDATA%\AgentHarness\Studio` for Studio and `%USERPROFILE%\.agentharness` for the CLI. Keep state outside the project. Use a writable folder beside the executable only for an explicitly chosen portable state path. Store credentials separately. Protect run files because prompts and command output can contain secrets.

Keep commands and project edits rooted in the selected project. Use the existing task tools for notes and scratch files. Show the saved plan through inspection. Defer Markdown export. A second editable plan would let the two copies drift. Retain unfinished work until explicit closure. Follow the [pre-release simplification plan](application-simplification-plan.md) for breaking changes. Support one checkpoint format and reject unsupported files without modifying them. Never reopen a closed run whose private files were discarded.

A private folder does not isolate a checkout. For concurrent project edits, select separate checkouts or Git worktrees explicitly. Do not create, merge or delete worktrees automatically. Host commands still have host permissions.

## Delivery order

Keep the existing projects. Start each change with a failing test through the affected boundary. Make the smallest contract change, fix the behaviour, run the focused suite and ask an independent validator to retest. Start the workspace tests immediately while the independent fixes proceed.

### 1. Fix the three independent runtime defects

| Change | Acceptance test |
|---|---|
| [Provider history](../src/AgentHarness.Application/ContextManager.cs) · Pair the original call with its [receipt](../src/AgentHarness.Domain/Message.cs) once for all providers. Never join history to evidence by position because recovery can add evidence alone. Remove dependence on the whitespace in [success labels](../src/AgentHarness.Adapters/Models/ChatRequest.cs). Keep pairs intact and mark excerpts as untrusted. | Capture the second outbound request from the real runner with fake HTTP. Successful and failed reads must keep their tool roles or blocks for Ollama, Chat Completions, Responses and Anthropic. Cover resume, compaction, repeated calls, tool-like user prose and text fallback. |
| [Tool registration](../src/AgentHarness.Adapters/Tools/Toolbox.cs) · Reject unsupported custom command registrations at composition. Validate the effective definition before invoking handlers. Only trusted execution paths may produce check evidence. | Invalid registrations call a counting handler zero times. Supported custom inspections and built-in commands still work. Update the [existing authority test](../tests/AgentHarness.Tests/Tools/ToolAccessTests.cs) to require early rejection. |
| [Output limits](../src/AgentHarness.Application/ModelInteraction.cs) · Apply the cap to the settled output token delta so estimates are counted once. Include tool arguments. Keep interrupted reservations conservative. | Test the limit and one over with and without reported usage, retries and fallback. Reject oversized answers and calls before dispatch. Label estimates and treat streamed text as provisional until accepted. |

### 2. Keep unfinished sessions recoverable

- Derive one closure rule from [State](../src/AgentHarness.Domain/State.cs) for the current format. Use the new checkpoint tag because the meaning of a completed attempt changed. Preserve direct answers, verified work, ordinary unverified work and abandonment as terminal. Missing or failed checks end the attempt with a nonzero CLI exit but keep files and allow explicit continuation. Distinguish an unknown tool name from a real denial. Refusals still require an operator decision.
- Make [all three cleanup paths](../src/AgentHarness.Application/AgentRunner.cs), allowed decisions, CLI and Studio use that rule. On continuation, start a fresh check and repetition scope. Preserve cumulative budgets and completed steps. Allow the required checks through normal approval even when final review has exhausted its amendment or all 20 steps. Never replay an uncertain effect automatically.
- Restart from disk after a missed check, repeated failure and refusal. Verify successful continuation, rejection of stale decisions, file retention through interruption and cleanup on closure. Test the full checklist, a corrected typo and duplicate startup against an unfinished run.

### 3. Prevent competing project writes

- Distinguish trusted [private task writes](../src/AgentHarness.Adapters/SessionStorage/TaskTools.cs) from project changes in the recorded operation. Saving a note must neither take a project lease nor invalidate a check. Verify the note survives restart of an unfinished run. Keep permissions and snapshot handling intact. Treat unknown effects conservatively.
- Use a cross-process workspace lease for cooperating harness runs under the same OS user. Share its location across CLI and Studio independently of state home. Canonicalize paths and reject unsupported aliases. Writers conflict on equal or ancestor/descendant roots. Independent worktrees and read-only runs can proceed.
- Acquire the session lease first. Before the first possible project change, try the workspace lease and hold it through the final checkpoint. On contention, stop before recording an intent and allow retry. Release on cancellation, failure and process exit. [MCP discovery](../src/AgentHarness.Composition/RuntimeFactory.cs) starts a process during composition. Treat it as a separate trusted launch outside the run guarantee.
- Test two processes with different IDs and state homes, nested paths, aliases, separate worktrees, cancellation and crash. Assert the losing handler never runs and has no pending action.

### 4. Bind verification to observed project inputs

- Fingerprint scoped inputs only before and after declared checks, then once more if the run could finish Verified. Include paths, dirty files, additions and removals. Document exclusions for generated output and repository metadata. An adapter observes the filesystem. Persist the scope version, observations and time with the evidence. [CompletionEvaluator](../src/AgentHarness.Domain/CompletionEvaluator.cs) uses only saved facts.
- Require exact successful commands and matching observations for Verified. A formatter that changes inputs invalidates prior checks. Run all required checks again on the resulting tree. Preserve actual failures as Failed. Missing, unstable or unreadable inputs give Partial. Keep existing invalidation for project writes, unknown effects and undeclared commands.
- Test stable checks, a later declared formatter, edits by another process, unreadable files and offline inspection after the project moves. Historical outcomes must stay unchanged. Matching snapshots cannot detect edits reverted between observations or establish the state of external services.

### 5. Measure before changing storage

Benchmark check scans on a large project and [checkpoint saves](../src/AgentHarness.Adapters/SessionStorage/Sessions.cs) at 10, 100 and 500 actions with fixed payloads. Record cumulative bytes, latency and peak memory. Confirm unchecked runs scan no files for verification. Address redundant reads first if material. Only consider immutable history segments if full rewrites still dominate. Preserve format validation, exclusive ownership, saved intent before effects and atomic replacement. Test crashes and corruption before changing formats.

### Measurements on Windows x64

Run `./scripts/measure-checkpoints.ps1 -FeedPath <candidate-feed>` with the local packages produced by [workspace verification](release-verification.md). The harness writes an intent and a result per action, with 1,024 characters of result data in both history and evidence. The benchmark reloads the final checkpoint. The working set is the cumulative process peak. These numbers describe one local Release run with other builds active.

| Actions | Cumulative bytes written | Mean per save | p95 per save | Peak working set |
|---:|---:|---:|---:|---:|
| 10 | 306,391 | 9.82 ms | 12.84 ms | 40.1 MiB |
| 100 | 28,671,175 | 21.17 ms | 27.38 ms | 60.4 MiB |
| 500 | 712,707,977 | 15.84 ms | 25.64 ms | 105.4 MiB |

The first scan of 10,000 newly created files (102,400,000 bytes, 100 folders) took 57.91 seconds. Subsequent scans took 1.72–2.12 seconds. A separate run on another local drive took 1.80–2.12 seconds per scan. Allow for slow first reads when setting time limits. One successful check usually requires three scans. Runs without required checks perform zero verification scans. Cancelling a post-check scan preserves the tool result without certifying the inputs.

A bound store now hashes its last saved checkpoint to avoid decoding unchanged JSON on every save. It rejects unexpected changes and resets that cache on a fresh lease. In a preliminary 500-action probe, the process peak went from 154 to 82 MiB and mean save time from 22 to 15 ms. That probe omitted typed history metadata and used a slightly different message shape between runs. Treat it as directional only.

Each atomic replacement still writes the full history. Total write volume grows quadratically. The 500-action run wrote about 713 MB across 1,000 saves. Defer segmented history until a representative workload justifies the extra recovery and crash-handling paths.

## Release checks

- Follow [coordinated verification](release-verification.md) using pinned packages and the local feed. Never rewrite unsupported sessions. Test duplicate startup, inspection and recovery against saved fixtures.
- Exercise the same missing-check case in CLI and Studio. Evaluation must independently detect a stale pass. Reuse outstanding checks to guide the next turn and keep plan progress advisory. Avoid another model review loop.
- Report simulated provider results separately from live smoke tests. No publication is part of this plan.
