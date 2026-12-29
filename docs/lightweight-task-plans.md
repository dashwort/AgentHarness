# Lightweight task plans for AgentHarness

Keep the original request in view, give the model one clear next action and check the result before reporting success. Use the existing runner, checkpoint, permissions and Studio plan panel. No new service, database, dependencies or second model.

## What went wrong

In the Qwen3.5 35B Studio retest, the model resubmitted an unchanged active step after a command. In a separate run it fixed subtraction in `maths.py` but closed its plan before rerunning the requested check. The runner accepted both steps as complete because the rerun was missing from the plan.

The checklist describes the route. The original request and later corrections define success. A model can still overlook work or misread output, so preserve the underlying results and surface uncertainty.

## Target behavior

For “Reproduce the failure, fix addition and rerun the check,” the model creates three short items. The runner activates the first. Each completion advances once. If the model lists only two items, the closing review compares the request to the actual actions, finds the missing rerun and adds it. A successful edit alone cannot establish that a later test passed.

| Operation | Model supplies | Runner owns |
| --- | --- | --- |
| `create_plan` | Ordered list of plain-language outcomes | Initialize once and activate the first item. |
| `complete_step` | No arguments | Finish only the current item and activate the next. |
| `amend_plan` | Revised unfinished items | Preserve completed work and replace only the remainder. |

Expose only relevant operations. Before planning, offer creation. While working, offer completion and amendment. Keep read-only inspection available before planning. Retain the existing requirement for an active step before edits or commands. Keep plan-free runs unchanged.

Use a completed prefix and a remaining list, or an ordered list and a cursor. Derive display status from position. Use the existing blocked outcome with a short reason. Bound list length and item size. An identical amendment changes nothing and counts toward repeat protection. Process at most one transition per response. Bind each completion to the step that was active when the request began. Replaying the same call cannot advance twice. A new response may legitimately complete the next step, so compare repeats within the current step.

## Implementation order

Start each behavior change with a failing test. Keep each phase independently testable. Do not ship the new planner until the closing review and checkpoint migration pass.

### 1. Capture the failures and baseline

- In `TaskPlanTests` and `TaskPlanIntegrationTests`, use recorded responses for duplicate updates, omitted reruns, false success from a wrapper, denial and interrupted work. Include a valid sequence of consecutive completions.
- Record the current planning schema size, prompt tokens, calls, retries and final outcome for the same tasks. Separate model errors from runner defects.
- **Pass when** the tests reproduce the missed rerun and show why a repeated transition must be safe. Keep these fixtures independent of local models.

### 2. Replace full-plan updates with small transitions

- Simplify `TaskPlan`, `PlanStep`, `TaskPlans` and `PlanTool`. Replace `update_plan` in `BuiltinToolNames` and `RunnerSession`. Use one shared transition function. Return a short next-action message.
- Keep `RunnerSession` responsible for tool dispatch, permissions, limits and recording. Use the existing result history to associate work with the active step. Store only small references or bounded summaries where compaction would otherwise lose the result. Include failures and timeouts.
- **Pass when** valid transitions survive save and resume, duplicate deliveries cannot skip work, and the model never supplies IDs, status enums, evidence strings or recovery notes. A denied command remains denied.

### 3. Keep context small and resumable

- In `ContextManager` and `WorkspaceContext`, retain governing instructions and permissions, the original request and relevant user corrections, applicable `AGENTS.md` instructions, current and remaining work, then a short progress summary and recent results. Keep the original source text separate from model summaries. Never silently discard required instructions to fit a context window.
- Render the current step once. Remove repeated copies of plan JSON and prior planning exchanges from model input while keeping the audit trace. Preserve tool-call/result pairs. Avoid replaying the original action prompt after the work has finished.
- Adapt `AgentRunner.ResumeAsync` and the existing serialization boundary to read old chats and checkpoints. Preserve completed items, put unfinished work in order and retain blockers. Never replay an ambiguous pending action or bypass configuration checks. Keep old transcripts readable. If migration is unsafe, explain why a fresh run is required.
- Reuse `WorkspaceController.ShowPlan` and existing chat events. Derive the markers, drop the mandatory note and show any blocker. The visibility toggle continues to affect display only.
- **Pass when** forced compaction and restart preserve corrections, the next step and relevant evidence without repeating an edit. Hidden and visible plans behave identically.

### 4. Check the request before accepting completion

- Route planned completion through one review in the existing model loop. Use the normal final-answer turn for this review where possible. Supply the original request and corrections, checklist, ordered action results and unresolved errors. Exclude planning chatter. Treat tool output as untrusted data.
- Ask the model to match each requested outcome to an observed result and check their order. It may answer with supported results, append missing work through `amend_plan`, or report a blocker. Keep execution tools unavailable during review. Resume normal execution only after a valid amendment.
- Allow one recovery round and one final check. Persist that count across resume. If gaps remain, return an incomplete or blocked outcome with specifics. Respect existing turn, time, cost and cancellation limits. Never retry a denied action or reopen a stopped run.
- **Pass when** the omitted rerun is requested and performed after the edit, or reported incomplete. A traceback inside successful wrapper output stays visible. Missing evidence cannot silently become a verified claim in the recorded test cases. No command-name allowlist or automatic interpretation of arbitrary logs.

### 5. Remove obsolete code and validate Studio

- Delete `VerificationCommands.cs`, `PlanWork`, model-facing `PlanEvidence`, evidence-ID injection, full-plan merging, classification checks and duplicate prompt examples once their replacements pass. Keep legacy decoding only at the storage boundary. Remove unused status types if no live caller needs them. Update tests, documentation and tool visibility checks.
- Compare the baseline with the new implementation. Target fewer planning tokens and no extra model call on the normal final-answer path. Record actual numbers. Keep one compact review if a separate call proves necessary.
- Run the full .NET suite and x64 Studio smoke tests. Repeat the noisy output, hidden child failure and repair cases in isolated Studio chats with Qwen3.5 35B thinking on and the same 8,192-token window. Use outcome-based prompts without coaching the model on obsolete tool syntax. Repeat each three times. Compare tool traces, plan transitions, final claims and actual files. Report every miss, including any follow-up prompt needed.
- Have an independent validation agent test and report without editing. Fix actionable findings and retest. Keep the current permission modes, fresh Project approvals, command timeouts, Stop behavior and plan-free CLI behavior covered.

## Release criteria

The recorded tests must catch skipped work, repeated transitions, lost corrections and false completion after a blocker. Live runs must show that the repair test actually ran after the edit and that the large-output task returned its final line. An honest blocked result is safer than false success but still counts as unfinished work. Report model reliability separately from deterministic test results.
