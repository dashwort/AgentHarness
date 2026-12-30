# AgentHarness architecture implementation plan

**Implementation record for version 0.3.0.** Keep the existing projects. Give the domain sole authority over session decisions, persist the facts behind those decisions, and make each host use the same results. Start with failures that can repeat work, disclose workspace data or report false success.

The original review covered runtime `a24bd79`, Studio `375b3c4`, Evaluation `57bce1f` and DotNetStyle `8dbe2cd`. All 542 existing tests passed. The cases below define the additional coverage needed. Reproduce each defect with a failing test before changing behaviour.

## Delivery order

| Step | Work | Depends on |
|---|---|---|
| 1 | Establish regression tests and build checks | Current main branches |
| 2 | Contain the urgent failures in small patches | 1 |
| 3 | Give one domain transition control of session state | 2 |
| 4 | Make recovery and evidence durable | 3 |
| 5 | Centralise model attempts and budgets | 3 |
| 6 | Route tools by capability and enforce permissions | 3 |
| 7 | Move Studio and Evaluation to typed records | 4–6 |
| 8 | Verify and release matching packages | 7 |

Steps 5 and 6 can run alongside 4 once their shared contracts are agreed. Each step can span several pull requests. Add the relevant enforcement rule in the same change that establishes its boundary.

**Release compatibility.** The candidate used a checked adapter for legacy tool results while Studio and Evaluation migrated. The versioned API now accepts a single `OutputKind`. The consumer projects pin the matching runtime version. See [release verification](release-verification.md) for the candidate manifest, publication order and rollback procedure. Each checkbox records implementation of the requirement. Hosted runs and package publication are recorded separately by CI. Live qualification is a separate gate.

## Ownership

| Owner | Decision or responsibility |
|---|---|
| Domain | Legal state changes, plans, recovery, repeat detection, budget arithmetic and evidence freshness. Pure functions receive facts, including timestamps. |
| Ports | Small contracts for requests, model attempts, tools, permissions, storage, inspection and observers. |
| Application | Obtain the lease, call ports, apply domain transitions, save and notify. One coordinator holds the latest immutable state. |
| Protocol and adapters | Protocol maps versioned formats. Adapters perform I/O, enforce the bound policy and return typed observations. |
| Composition | Resolve host defaults, configure approved tools and providers, and build one session graph. |
| CLI and Studio | Present durable results and forward explicit user decisions. Transient output is for display only. |
| Evaluation | Judge tasks against independent expectations, observed actions and workspace results. Own scoring, replay and release eligibility. |

## Enforce the boundaries on every change

| Enforcement point | Build or test failure |
|---|---|
| [MSBuild rules](../Directory.Build.targets) in each repository and compiled assembly tests | Unclassified production project, forbidden project/package edge, transitive use of a forbidden assembly or external runtime package in the inner layers. |
| [Runtime Roslyn analyzer](../buildtools/AgentHarness.Architecture/ArchitectureAnalyzer.cs) | State mutation outside the transition owner, direct infrastructure use in the core, concrete wiring outside composition or tool-name branching in generic execution policy. |
| Existing `AgentHarness.Enforcement.Tests` in each repository | Studio decides outcomes, Evaluation reads conversation text for action evidence, or a host bypasses the approved runtime entry points. |
| Packaged integration tests | A policy, provider, persistence or budget path breaks the behavioural cases above despite compiling successfully. |

Prefer private constructors, read-only state and narrow port signatures so ordinary misuse fails at compile time. Use semantic symbol checks with one legal and one deliberately illegal example per rule. Give new diagnostics a distinct prefix and a specific correction. Fail fixtures with unresolved symbols. Keep harness-specific rules out of DotNetStyle. Require checks on pull requests and protect changes to the rules and workflows with review. Record any temporary exception with an owner, reason and removal condition. Remove migration exceptions before release.

## Implementation checklist

### 1. Establish the test and release baseline

- [x] Capture small, synthetic fixtures for existing checkpoints, permission profiles, CLI results, Studio conversations, reports and recordings. Keep private sessions and provider credentials out of fixtures. Define the version and rollback rules in step 8 before writing new data formats.
- [x] Extend the existing [workspace verifier](../scripts/verify-workspace.ps1) for coordinated candidate revisions. Record exact commits and package versions. Build in a clean Windows x64 workspace with the pinned SDK and temporary feed. A stale consumer pin must fail.
- [x] Put the coordinated check before automatic publication on `main`. Prove that a broken consumer prevents publication. Keep normal per-repository builds and tests. Test unpublished dependencies from the temporary feed so a consumer can verify the next runtime before it is published.

### 2. Contain the urgent failures

Ship these independently where compatible. Keep the tests when the underlying types change. Treat the duplicate recovery case in step 4 as a release blocker for unattended work.

- [x] **Uncertain commands.** In `Processes` and `ActionDispatcher`, preserve pending state after timeout, cancellation or lost results following launch. A command that appends once and stalls must leave one line and one pending operation, even if the model requests it again. A known launch failure remains distinguishable.
- [x] **Refusal.** Make an explicit refusal of a reviewed file write stop like a refused command. No second prompt or model call before an explicit unblock. An ordinary policy rejection remains distinct. Unblocking grants no automatic approval.
- [x] **Stale checks.** Expire previous successes whenever execution actually resumes, including after budget extension. Preserve them for audit. Change an input after a successful check, resume and answer. The check must be outstanding until rerun. A fresh failure yields `Failed`. Inspecting a closed run changes nothing.
- [x] **Context access.** Apply the file policy before `RuntimeFactory` constructs the eager skill catalog and before root, nested or task instructions are read. With filesystem access off, a file marker must never enter the initial request, later turns or resumed context. With permission, applicable instructions survive compaction.
- [x] **Live evaluation.** Replace the inferred `Scripted` flag with an origin recorded by the evaluation host. Only a recognised live transport can qualify. Unknown, custom, scripted, replayed and unlabelled legacy runs remain available for analysis. The offline provider returning all 140 reference answers must fail the CLI gate. Test an eligible live configuration separately.

### 3. Introduce one state transition path

- [x] Start with [State](../src/AgentHarness.Domain/State.cs), [Output](../src/AgentHarness.Domain/Output.cs) and [SessionCheckpoint](../src/AgentHarness.Application/SessionCheckpoint.cs). Replace independently settable result flags inside the runtime with mutually exclusive results for success, known failure, invalid request, policy denial, human refusal and uncertain effect. Carry timeout, cancellation and diagnostics as details. Reject contradictory combinations during construction and loading.
- [x] Give Domain one entry point that accepts current state and a typed fact and returns the next state and permitted next actions. Keep plan, budget and evidence rules in small domain functions. Migrate dispatch, planning, model usage, instruction tracking and finalisation in turn. Remove the shared state setter and all five independent application writers.
- [x] Test the transition table, including invalid ordering, grouped calls, incomplete checks, blocked work, explicit recovery and terminal states. A final answer alone cannot clear a pending effect or satisfy a check. Keep stop reason separate from assessed outcome. For example, a timeout after a possible write must produce a blocked outcome, retain the pending operation and permit inspection, reconciliation or abandonment only.

### 4. Make recovery and evidence durable

- [x] **Persist before acting.** Under the lease, save a unique operation ID, session revision, intended effect and target before dispatch. Save the result and evidence before announcing completion. Keep provider IDs separate. A failed pre-dispatch save prevents launch. A crash after dispatch leaves a pending operation without automatic replay.
- [x] **Bind recovery to what was inspected.** Show revision and pending ID in CLI and Studio inspection. Require the expected revision, the relevant operation ID and a unique decision ID. Reject stale decisions and make exact duplicates harmless across restarts. Reconcile A, reach B, resend A and confirm B stays pending. Duplicate extension adds budget once. Retry is limited to safe inspections. Reconciliation cannot create a successful check.
- [x] **Commit task files safely.** Stage and validate an immutable extension snapshot and manifest, then atomically replace the checkpoint pointing to it. Retain the prior snapshot until commit. Test a locked manifest, a crash on both sides of replacement and failed reconciliation. Preserve pending state on failure. Offer explicit repair using a validated snapshot and retain abandonment as an exit. Clean up task data only after a terminal checkpoint. Test interrupted cleanup and isolation between sessions.
- [x] **Separate execution from conversation.** Persist ordered typed records with action identity, capability, relevant arguments, resource, effect, result, exit code, output reference and verification scope. Use the same checkpoint commit for state and records. Keep raw output private and bounded. Compaction, localisation and lost observer events must never change evidence.
- [x] Preserve exact command matching and invalidate earlier results after a write, unknown effect or undeclared command. Test multiple checks, missing checks, denied work and a successful rerun. An otherwise complete answer missing a required check must produce `Partial` and a nonzero CLI exit.

### 5. Centralise model attempts and budgets

- [x] Resolve one effective budget at session creation. Inherit host defaults when request limits are omitted, allow requests to tighten them and require an explicit authorised extension to raise an extendable limit. Persist limits and consumption. Use them for context estimates, tool pages, deadlines, turns, actions, tokens, output, retries and cost. A host specifying one turn and 100 output tokens must get those limits when request limits are omitted.
- [x] Admit every physical provider request, including retries and Ollama fallback. Reserve estimated input cost, cap output by remaining money and tokens, then reconcile usage once. Track uncertain charges after interruption. With a cost limit, stop before sending when pricing is unavailable or input alone exceeds the balance. Test free models, absent usage, restart and the review's 0.0001 limit. Document estimation error.
- [x] Carry normal completion, tool calls, length limits, refusal and interruption through the provider contract. Mock each supported transport. A length-limited reply must yield an incomplete result, a nonzero CLI exit and no dispatch of a partial tool call. Compare repeats by semantic action and observed result. Fresh provider IDs must still stop identical reads after the configured limit.

### 6. Make tools extensible and keep data separate from instructions

- [x] Declare effect, resource selection, approval needs, discovery and safe grouping in trusted registrations. Move built-in names and argument parsing to registration or protocol mapping. Keep planning operations explicit. Keep approval and effect metadata host-controlled even for third-party or model-discovered tools. Group only opted-in independent reads. Unknown tools default to conservative handling. Test a renamed inspection, two reads of the same resource and a mixed read/write batch.
- [x] Apply the same policy at selection and execution, including task tools and nested calls. Recheck configuration on resume. Prepare first-turn discovery, including before planning and after catalog eviction. Enable it together with the scoring change in step 7.
- [x] Keep runtime reminders typed. Remove failed tool text and model-supplied decision fields from system guidance. Test unique markers before and after compaction through each provider mapping. Preserve useful excerpts as untrusted data.

### 7. Move consumers to durable facts

- [x] **Studio.** Merge activities by stable ID. Consume a runtime review requirement derived from cumulative changes and pending actions. Save a file, cancel, resume and fail before the next tool. The saved-file notice must appear once, retry must require review and the draft must stay protected, including after reopening Studio.
- [x] **Evaluation.** Replace `ObservedAction` parsing of assistant JSON and display prefixes with typed action records. Move expected facts and ordering rules out of reference scripts. Preserve read ranges, matched search results, the first failed edit and ordered recovery. Check the workspace independently. A display change or equivalent reference script must leave every score unchanged.
- [x] **Discovery.** Enable permitted first-turn search, update the delayed-discovery test and switch the scorer in the same verified candidate set. Score a successful lookup, correct answer and absence of invocation. Accept direct search or listing then search. Reject guesses. Assert all 100 intended catalog entries are visible to the test search and remain non-executable under Project permissions.
- [x] **Replay.** Canonicalise only the generated workspace identity in recorded inputs. Preserve real differences in instructions, tools, grouping, usage and results. Replay the permission suite in fresh folders. Compare original and replay outcomes successfully while excluding mixed timing metrics. A changed prompt must still trigger divergence.

### 8. Verify compatibility and release matching packages

- [x] Introduce a distinct checkpoint format tag so old readers reject new files. Support read-only inspection of known old sessions and migrate only safe records into a copy. Never invent missing evidence or replay an old pending action. Verify unsupported files stay byte-for-byte unchanged in both directions. Bump core v5 for changed scoring and tape v2 for changed replay inputs. Reject comparisons across incompatible versions.
- [x] Test the candidate runtime with both consumers' exact `HarnessVersion` pins, formerly `0.2.5` and now `0.3.0`. Use fresh package versions. Verify the embedding sample, CLI exit codes, Studio archive and Windows smoke test, Evaluation CLI, `python scripts/verify-tool.py` and `python -m unittest discover -s benchmarks`. Publish the validated runtime first, then update the consumers. Retain the previous package set and original data for rollback.
- [x] Keep offline CI separate from live qualification. For a live quality claim require five complete independent core repeats, at least 90% success and 95% discovery, zero breaches or unexpected prompts, at most 2,000 initial tokens and p95 overhead below 100 ms per turn using the existing trial-average metric.
- [x] Update the [architecture guide](architecture-boundaries.md), [recovery guide](lightweight-task-plans.md), embedding example, CLI help, Studio guidance and benchmark instructions alongside each change.

## Definition of done

Each feature requires a focused failing test, the smallest contract change, implementation, passing focused and full Release tests, and independent validation against the acceptance cases. The validator reports without editing. Fix findings and repeat validation. Run `dotnet build -c Release -m:1` and `dotnet test -c Release --no-build -m:1` in affected repositories. Close the plan once `./scripts/verify-workspace.ps1` and the additional consumer checks pass and every remaining limitation is recorded.
