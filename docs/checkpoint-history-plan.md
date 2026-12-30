# JSON checkpoint and append-only session history

**Implemented for runtime 0.5.0.** Each new message, observation and recovery decision is appended once. A small checkpoint commits the additions at the existing save points. Keep v3 files untouched and use their original runtime for rollback. There is no migration or compatibility reader.

[The v3 benchmark](session-reliability-plan.md#measurements-on-windows-x64) wrote 712,707,977 bytes across 1,000 saves for 500 actions. This is cumulative write volume. In v3 every save rewrote previous results, including saves that changed only the budget. The [v4 measurements](#benchmark-results) cover the same payload with an initial checkpoint added to both versions.

## Ownership

| Owner | Change |
|---|---|
| [Sessions](../src/AgentHarness.Adapters/SessionStorage/Sessions.cs) in Adapters | [SessionLease](../src/AgentHarness.Adapters/SessionStorage/SessionLease.cs) controls commits. [CheckpointFile](../src/AgentHarness.Adapters/SessionStorage/CheckpointFile.cs) handles the JSON projection and replacement. [SessionHistory](../src/AgentHarness.Adapters/SessionStorage/SessionHistory.cs) streams and hashes the prefix. [HistoryLine](../src/AgentHarness.Adapters/SessionStorage/HistoryLine.cs) checks suffixes. Both paths use [Paths.Inside](../src/AgentHarness.Adapters/Security/Paths.cs). |
| [SessionTransitions](../src/AgentHarness.Domain/SessionTransitions.cs) in Domain | The restore method attaches the three arrays once and calls [EvidenceRules.ValidateStored](../src/AgentHarness.Domain/EvidenceRules.cs). Preserve the saved revision, metrics and decisions without replaying facts or emitting events. |
| [ISessionStore](../src/AgentHarness.Ports/Outbound/ISessionStore.cs) and Application | The signatures and save order remain unchanged. Direct writers must lease, load and persist the initial state before adding history. [AgentRunner](../src/AgentHarness.Application/AgentRunner.cs) already leases and loads before writing. [ExecutionLoop](../src/AgentHarness.Application/ExecutionLoop.cs) already saves the initial state. |
| CLI, Studio and Evaluation | Continue consuming hydrated state and [SessionArchive](../src/AgentHarness.Composition/SessionArchive.cs) inspection. Keep file offsets, hashes and JSON out of consumers. |

The [architecture analyzer](../buildtools/AgentHarness.Architecture/ArchitectureAnalyzer.cs) enforces state ownership through ARH001. Keep that rule intact. The domain restores the saved revision through this method.

```csharp
public static State Restore(
    State snapshot,
    ImmutableArray<Message> history,
    ImmutableArray<Evidence> evidence,
    ImmutableArray<RecoveryDecision> recoveries)
```

Keep the existing seven assemblies. No new dependency, event sourcing, background writer, compaction or database. Keep the session lease ahead of the workspace lease. Leave private extension snapshots, large outputs, cleanup and diagnostic `trace.jsonl` alone.

## File contract

Under `<home>/runs/<id>/`, both files are private and required for an existing run.

**`checkpoint.json`** holds the required format tag `agentharness-run-v4`, a nonnegative 64-bit `committedHistoryBytes`, `historySha256` and the current `state`. The checkpoint alone selects the committed prefix of the log. Keep the request including prior conversation, plan, pending call and operation, extension snapshot reference, reservation, budgets, evidence scope, verification, revision and all other live fields.

Use a private copy of [Wire.Checkpoints](../src/AgentHarness.Protocol/Wire.cs) with a [State](../src/AgentHarness.Domain/State.cs)-only metadata modifier. Omit the three growing arrays and computed getters. Reject inline copies of the arrays on read. Keep the existing converters and typed identities. Leave the shared options unchanged. This avoids a second hand-maintained list of all live fields.

**`history.jsonl`** holds one line per save with additions. Each line contains the save revision and three required arrays with just their new suffixes. Use compact UTF-8 without a BOM, escape embedded newlines and include one LF in the byte count and checksum. Use the private checkpoint serializer for typed messages and evidence. Recovery decision IDs must be present and unique. Pending effects must retain their operation ID. Allow gaps between increasing line revisions because a save may contain several transitions or no additions.

| Save | New messages | New evidence | New recoveries |
|---|---:|---:|---:|
| Initial checkpoint, budget, pending intent or notification count | 0 | 0 | 0 |
| Completed action | 2 | 1 | 0 |
| Reconcile an uncertain operation | 0 | 1 | 1 |
| Extend a budget | 0 | 0 | 1 |

Skip the line when all three arrays are empty. [Recovery](../src/AgentHarness.Domain/SessionRecovery.cs) can record evidence without a model exchange. Preserve message pairs, provider call IDs, receipts, output references and workspace observations. Never match messages to evidence by array index.

Use standard SHA-256 of exactly the committed bytes, including the standard digest of an empty file. Reuse the [IncrementalHash pattern](../src/AgentHarness.Adapters/SessionStorage/ProjectInputs.cs). Seed it by streaming the committed prefix once at writer load. Feed only appended bytes thereafter and call `GetCurrentHash()` without resetting. This checks accidental corruption on reopen and inspection. An external writer able to replace both files is outside this guarantee.

## Commit protocol

1. **Open.** Allow one active writer ID per `Sessions` instance. Require a matching lease and validated load before saving. Only two absent files mean a fresh run. Reject either orphan before [private files can be discarded](../src/AgentHarness.Adapters/SessionStorage/SessionExtensions.cs). Treat access errors as failures. Hold the existing run lock and keep the log handle open for the lease, allowing readers and excluding competing writers where supported. Dispose the handle, hash and cached state with the lease. A failed competing lease must leave the active writer alone.
2. **Prepare.** Validate the full state as today. Compare the small checkpoint byte-for-byte with the copy captured at load or the last commit. Check log length against the committed offset. Reject wrong IDs, overlapping saves, older revisions, changed data at the same revision, shrinking arrays and edits to committed entries. Identical retries are a no-op after these checks. Compare shared immutable arrays by identity first, then compare the old prefix in memory. For a repeated revision the reduced checkpoint must match the committed bytes too. Serialize only additions. Accept cancellation here, leaving the previous writer state usable for the loop's non-cancellable final save.
3. **Append.** Check cancellation once more, then finish the short commit without cancellation. For a fresh run require empty arrays, create an empty log exclusively and publish the actual initial checkpoint. Never invent a baseline from a later state. On subsequent appends remove only bytes beyond the verified offset, write the line, flush it to disk, advance the incremental hash and prepare the new offset. Metadata-only saves leave the log untouched.
4. **Publish.** Write the reduced checkpoint to a unique temporary file in the same directory. Flush to disk and close it. Atomic replacement of `checkpoint.json` is the sole commit point. Update the cached checkpoint and state after success. A failure after append or an uncertain replacement invalidates the writer until a new lease and load. Propagate the error. Temporary file cleanup must not mask the result. Never retry the effect because a save failed.

The [dispatcher](../src/AgentHarness.Application/ActionDispatcher.cs) must still persist intent before calling the handler and persist known results before notifications. [ModelInteraction](../src/AgentHarness.Application/ModelInteraction.cs) must still save reservation and settlement independently. Keep these guarantees even when a save appends zero bytes.

## Read and restart

Use the same validated reader for load and offline inspection. Capture one checkpoint first. Validate tag, ID, required fields, offset and digest before trusting the log. Read exactly the selected bytes, even if a writer appends concurrently. Reject a short log, malformed UTF-8, missing final LF, missing arrays, empty records, invalid revision order, revisions beyond the checkpoint and checksum mismatches. Build the collections in a single pass and call `SessionTransitions.Restore` once.

Inspection needs its own reader and hash. It creates no files, takes no writer lease and never advances a writer's cursor. On Windows open checkpoint readers with `FileShare.ReadWrite | FileShare.Delete` and let history readers share with the active writer. An inspection racing a commit can see either complete revision. Ignore the tail even if it contains invalid bytes. Only a validated writer may truncate it. Windows can briefly deny replacement during inspection. Retry only the rename up to four times, then fail the save and require a fresh lease.

| Interruption or fault | Required result |
|---|---|
| Crash between empty log creation and first checkpoint | Reject the orphan. Keep files intact and start with a fresh ID. |
| Intent save fails | Handler count remains zero. |
| Tool may have run, partial or complete line written, old checkpoint still present | Pending operation remains unresolved. Ignore the tail even if it parses. Do not replay the tool. |
| Replacement succeeds before notification | Restore one result with the original operation ID. |
| Reconciliation interrupted or resubmitted | Before replacement the operation stays pending. After replacement the same decision ID and payload are idempotent. Reject conflicting reuse. |
| Unsupported tag, missing file or corrupt committed prefix | Reject before repair, cleanup, model request or tool dispatch. Preserve both files. |

Target process crashes on supported local filesystems. Atomic replacement and flushing do not establish universal power-loss durability. The lease coordinates cooperating processes. Same-length external edits to history may only be detected on the next verified read.

## Test coverage and delivery

- [Storage tests](../tests/AgentHarness.Tests/Runtime/CheckpointHistoryTests.cs) cover typed IDs, Unicode, long records across buffer boundaries, exact retries, conflicting revisions, cancellation, corruption, missing identities and a real Windows replacement failure after append.
- [Restart tests](../tests/AgentHarness.Tests/Runtime/CheckpointRestartTests.cs) terminate a writer after a counted effect. They also stage complete and partial recovery lines beyond an old checkpoint and check that repeated decisions cannot repeat work.
- [Concurrent inspection](../tests/AgentHarness.Tests/Runtime/CheckpointInspectionTests.cs) races readers against recovery commits. [Archive tests](../tests/AgentHarness.Tests/Cli/SessionArchiveTests.cs) verify older formats are rejected without modification.
- [Domain tests](../tests/AgentHarness.Tests/Runtime/TransitionTests.cs) check the revision and evidence scope after restore. [Architecture tests](../tests/AgentHarness.Enforcement.Tests/Readability/ArchitectureTests.cs) retain the state ownership rule.
- Run [coordinated verification](release-verification.md) with matching runtime pins. This exercises the [packaged C# example](../examples/Program.cs), CLI and Studio continuation, and Evaluation checks. The Evaluation tape format remains independent of the session format.

## Benchmark results

Use the same [measurement script](../scripts/measure-checkpoints.cs) against two separate local package feeds. Each must contain one version of the adapters package and its matching dependencies.

```powershell
./scripts/measure-checkpoints.ps1 -FeedPath $v3Feed -CheckpointsOnly
./scripts/measure-checkpoints.ps1 -FeedPath $v4Feed -CheckpointsOnly
```

The synthetic workload saves the empty session, then an intent and a result per action. Each result contains 1,024 characters in both history and evidence. The script adds the size of every checkpoint replacement and the increase in log size. These are logical file bytes, excluding filesystem metadata, traces, companion files and storage device write amplification. The final size includes both required files for v4. Reopen uses a fresh store after lease disposal and may benefit from the filesystem cache.

Windows x64, .NET SDK 10.0.402, Release, two logical processors exposed to .NET. The figures below use the final package pair, 0.4.0 and 0.5.0, with other build activity on the machine. Times are milliseconds. Peak working set is cumulative within each process.

| Format | Actions | Bytes written | Final bytes | Mean save | p95 save | Reopen | Peak MiB |
|---|---:|---:|---:|---:|---:|---:|---:|
| v3 | 10 | 307,365 | 29,444 | 15.67 | 20.93 | 23.83 | 40.1 |
| v3 | 100 | 28,672,150 | 285,549 | 25.49 | 33.43 | 28.14 | 59.2 |
| v3 | 500 | 712,708,952 | 1,424,351 | 16.86 | 27.31 | 25.55 | 101.3 |
| v3 | 1000 | 2,849,158,955 | 2,848,354 | 16.80 | 25.94 | 50.73 | 142.9 |
| v4 | 10 | 51,210 | 29,977 | 9.15 | 10.99 | 23.62 | 39.5 |
| v4 | 100 | 504,717 | 291,264 | 10.10 | 12.74 | 31.91 | 50.6 |
| v4 | 500 | 2,522,631 | 1,453,268 | 11.13 | 18.40 | 33.35 | 60.1 |
| v4 | 1000 | 5,049,634 | 2,906,771 | 9.67 | 12.38 | 26.32 | 61.6 |

**Both write targets passed.** At 500 actions v4 wrote 99.65% fewer bytes than v3 against a 90% reduction target. Doubling the actions from 500 to 1,000 multiplied v4 writes by 2.002, within the 2.2 limit. At 1,000 actions the reduction was 99.82%. The final files together occupied 2.05% more space than the previous single file. The benefit is avoiding repeated rewrites over the life of a run.

Treat latency and memory as local observations. The extra flush on result commits can cost time on slower filesystems. The mean and p95 save times were lower across this run. Reopen at 500 actions took about 8 ms longer. Loading and inspecting still read and validate the committed log. Repeated immutable array copies, in-memory prefix comparisons and full evidence validation can still cost quadratic CPU over a session. No claim of linear total runtime follows from the byte counts.
