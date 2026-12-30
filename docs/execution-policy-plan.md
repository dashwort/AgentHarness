# Simpler tool use, outcomes and output limits

Implementation record based on runtime 9aa0285, Desktop main 962b58b and Evaluation 18fff09. The original proposed gates are retained below. The decisions in section 5 and the results section describe the candidate.

## Evidence and scope

- Two Studio runs read the same unseen marker successfully. Each took four model calls and three actions (read, create plan, complete step). One answer denied the read, one was exact. Neither compacted. The first model invented an enable-tools task after the harness asked for a plan to enable tools. The reminder may have contributed. The earlier conversation also contained an unrelated “do not use tools” instruction. The saved evidence cannot isolate the cause. Preserve the actual evidence and make the straightforward path easy. Do not promise truthful prose.
- Both runs stopped Completed with outcome Unverified. Studio had supplied no required checks. CompletionEvaluator counts any non-control action, even Inspect. A correct read is an answer, with no independent verification claim.
- The calculator request had Full Access. The model planned two steps, then used 2,048 output tokens on its second call (2,300 cumulative). Only create_plan executed. The run stopped OutputLimit with a 16,384 window and 250,000 total budget. We cannot distinguish hidden reasoning from incomplete arguments. Do not execute or replay that task.
- Keep the existing C# boundaries. Domain owns completion and admission. Application assembles prompts and controls attempts. Adapters translate provider events. Desktop displays runtime facts. No task classifier, new service, checkpoint format, model-specific switch or dependency.

## Decisions after the two reviews

The architecture review identified missing usage on length stops, replay grouping and evidence across resume. The simplify review identified a shared rule, a misleading paused state, and the cost of a second long generation. Both changes to policy can ship independently of automatic retry.

| Case | Expected result |
| --- | --- |
| Direct conversation or successful inspection only, no checks | Answered, rendered Completed. No checklist required in BeforeWork. |
| Change, command, unknown effect or failed inspection with no checks | Never promote to Answered. Preserve stricter stops, otherwise Unverified. |
| Declared checks | Existing fresh evidence rules decide. A file read does not satisfy a command check. |
| Truncated generation | No calls from that response. Recover once only under section 3B, otherwise OutputLimit and Partial. |

## 1. Make inspections a complete path

Start with failing tests in Runtime/TaskPlanIntegrationTests, RuntimeGuidanceTests, ContinuationTests and provider request tests. Capture the next outbound compatible request with a recording handler. Use generated values and an earlier unrelated user instruction. Assert the call ID, matching tool role and exact payload survive and the current objective is clear. Exercise small context and the existing fallback too.

- In BeforeWork keep PlanTool.Visible's initial inspections and control tools. Share one small Application decision between PlanCoordinator.ReviewAnswer and ContextManager using the domain fact in section 2. Require BeforeWork, an empty unblocked plan, no outstanding requirements or pending operation and no unacknowledged denial. Preserve the existing history-free direct answer path and explicit check assessment. With no steps and only safe inspections or no actions, allow a direct answer and clear the empty plan via the existing PlanChanged transition. Keep the original conversation case. Use typed evidence, never prompt keywords or history length. Do not allow failed or denied work to become successful by this shortcut.
- Align ContextManager.PlanGuidance and AddReminder. After a successful read reuse the ordinary exact-format objective reminder. Keep the tool output in its existing untrusted result message. If more work requires a change, plan first. Remove the instruction to enable tools and the general claim that all tool use needs a plan. Update the premature-call rejection in PlanCoordinator.HandlePlanCall too. Test actual dispatch as well as visibility. During review say that earlier observations still apply and describe the actual limited tools. Preserve untrusted data boundaries. Do not add extra calls to judge prose.
- Keep Required strict, None unchanged and any started plan binding. Verify read then write, commands, private writes, unknown effects, declared checks, retries and resume cannot bypass existing planning, approval or workspace checks. No special handling for the sample tasks.

## 2. Separate an answer from verified work

Write table tests first in Runtime/VerificationTests and Desktop Chat tests. Add one pure predicate on the existing CompletionEvaluator for the full evidence sequence. Every item must have Result == Success and Effect either Inspect or Control. Empty evidence qualifies. Reuse this fact in WithoutRequirements and the Application decision. Do not slice at EvidenceStart, which scopes fresh checks. Update TaskOutcome.Answered XML docs. Test a failed read followed by success, a pre-resume write followed by a read, and a denied operation. With no external effects beyond successful Inspect and internal Control, return Answered. Keep Unverified for Write, PrivateWrite, Command, Unknown or failed inspections. A later read must not hide earlier edits. Keep existing non-completed stops, pending operations, unresolved work, denied actions and explicit check precedence. Only the existing fresh-check path can produce Verified. Do not upgrade stale or failed verification.

Studio ChatOutcome already projects Answered as Completed. Keep evidence in the timeline. Check ChatOutcome.ForHistory and Evaluation consumers for assumptions. Test both a direct read with no steps and a voluntarily planned read. Avoid classifying twice in Studio.

## 3A. Give new runs more room and make stops understandable

First extend AttemptSettlementTests and ProviderTerminationTests. Cover native length endings, overrun, tiny budgets, split calls, cancellation, partial text, transient errors and fallback. Keep existing terminal fixtures by disabling retry explicitly or using a non-eligible case. Assert physical calls, usage, attempts and actual effects.

- Raise the default per-call ceiling from 2,048 to 4,096 for new runs that use the fallback default. Share one constant between Limits and ModelProfile. Keep CLI --output, explicit smaller limits, host caps and resume rules. Desktop ChatModelOptions.CreateLimits should inherit it. Keep the existing run budget, context and reasoning settings independent. Keep explicit ModelCatalog values and user overrides intact. Cap by the actual window, cost and remaining run tokens. Test small windows and old saved host limits. Configuration stays in the existing runtime and CLI options. Defer a Studio tuning control until there is evidence it is needed.
- Keep explicit provider length distinct from reported usage exceeding admission. ModelStream knows the finish reason. Preserve the distinction through settlement in ReadAttempt. When generated usage is missing on length, use the existing Settle estimate path with at least the admitted output, flag the estimate and preserve any larger estimate for overrun detection. A hidden-reasoning response with no visible text must never count as zero. Keep Reason.OutputLimit externally. The compatible adapter already sends max_completion_tokens. Never execute a truncated response, even if a call parses.
- The existing context event reports a requested maximum before admission. Record the actual admitted maximum and termination cause on the existing attempt diagnostics after admission. Keep them separate from the configured ceiling and cumulative usage. Avoid recording raw prompts or responses.
- Baseline the change alone. A 4,096-token call may run longer, especially on local hardware. Include token cost and wall time in the comparison.

## 3B. Bound automatic recovery and measure it separately

1. In ModelInteraction.ReadModel use the existing physical attempt loop. Only the first attempt in a logical turn can trigger length recovery. Require explicit provider length, no streamed text or reasoning summary, no error or usage overrun, no previous transient retry or text fallback, and a retry remaining. ModelStream.Received includes usage and finish events, so do not use it to infer visible output. Never retry a refusal, interruption or cancellation as length.
2. Settle and persist the first attempt. Rebuild the input once through the existing context construction and observation path. Add one temporary instruction to return a smaller single action or concise answer. Keep the original objective, previous evidence, pending guidance and permitted tool set. No partial response, new session, persistent retry flag or extra provider call for summarisation. Skip recovery if input is unchanged or the instruction would displace required evidence.
3. Recompute prompt size, context usage and peak metrics. Reuse AttemptBudget.Admit with current usage, including the second prompt, within the existing deadline. Respect explicit model and host ceilings. If admission fails, make no call and surface the actual blocking limit. Charge both physical attempts against one logical turn and count the replacement against the retry allowance. The replacement is final even on another length, transport failure or fallback request. Emit one retry event. Do not chain fallback or transport retries after it.
4. Test a successful prior operation, truncated write call and corrected write with one counted effect. Include zero retries, missing generated usage, insufficient remaining budget, cancellation during replacement, previous fallback, crash after reservation and after settlement. Never dispatch partial calls, replay prior work or concatenate partial deltas. Recovery after process death follows existing reservation and pending-operation semantics. No exactly-once guarantee for model calls across restarts.
5. Record and replay a one-turn run with two attempts. Evaluation Replay/Tape.ValidateAttempts currently ends a turn on normal responses, including length. Handle a nonfinal eligible length plus its one replacement as a group. Retain terminal length as valid and reject extra attempts. Verify the existing Recording.Hash and Playback comparison for both inputs, including changed MaxOutput. Regenerate affected synthetic fixtures without weakening matching. No tape format change unless tests show grouping cannot be represented.
6. Ship automatic recovery only if it rescues repeatable failures beyond 3A within the same budgets. Retain 3A and the actionable stop if it merely adds latency. Record this decision with the comparison. No extra strategy class or runtime feature flag.

## 4. Integrate with the current Studio branch

- Preserve project library, folder navigation, permissions, drafts, task timeline, compact view and PlanExpanded. PlanVisible and PlanExpanded are display choices. Do not use them to control runtime policy. Check TaskProgress.Create, TaskPlanViewModel, ChatOutcome and existing stopped-message mapping. A direct answer must not leave a planning spinner or empty checklist. Keep TaskPlanViewModel and TaskPlanView unchanged unless a failing test requires otherwise.
- At 162fc09 TaskProgress.Describe returns Paused for unfinished inactive plans. Test OutputLimit at cursor 0/2, 1/2 and 2/2 in TaskProgressTests. For unfinished plans use Run stopped with BuildSteps to preserve progress. Avoid Unsuccessful there because it marks every step done. At final review preserve the distinction between marked done and confirmed success. Keep real pauses, cancellation, approval and blocking distinct. Verify both compact and expanded modes, hide/show, reopen and chat switching.
- Map OutputLimit once in ChatOutcome.Finish, retaining saved-file and error details. Suggested copy is “The model reached its reply limit. Earlier steps may have run. Check progress before asking for a smaller next step.” No automatic rerun button. Keep the raw reason for diagnostics.
- Test using synthetic legacy and current profiles, then the actual packaged app with a disposable read-only chat. Click through switching chats, collapsing and expanding progress, Settings, inspector and tools. Check no existing chats or credentials are modified. Do not modify the UI branch for this plan.

## 5. Investigate premature and repeated step completion before final review

After the core changes, reproduce a plan that advances on control calls alone, duplicate steps and repeated work. Compare actual provider calls, durable actions, cursor and Studio projection. Add failing cases before correcting the smallest responsible layer. Require independent evidence of progress for actionable steps, preserve legitimate direct answers and checks, and test failure, amendment and resume. Test the packaged app with the existing profile and a live model using disposable files. Compare file contents and operation counts with visible progress before final reviews.

### What the traces showed

The original runtime accepted consecutive `complete_step` calls without a matching action. A successful checklist change cleared the action key before recording, and filtering the entire planning history hid rejection feedback. The reminder also told the model to close a reporting step. One baseline run inspected a file, failed to create an empty plan, invented an unrelated step and closed it. Another made both requested writes before marking either done. Counting actions since the last completion would have rejected the second case.

### Decision for Studio

- Keep the existing cursor and checkpoint. In `BeforeWork` use one operation per entry with the registered tool name and exact resource. Compare against the durable intent before a change and against the successful observation before advancing. A command also needs exit code zero. Keep incidental inspections available. A successful write advances immediately, so a later write cannot consume the first result.
- Remove manual completion from this mode and reject fabricated completion calls. Keep the most recent failed planning exchange for correction and retain action keys. Reject adjacent duplicates, repeated creates and replacing all pending work with inspections. Allow rechecking after an edit. Persist the observed action and advanced cursor together before raising progress. Display no command arguments in Studio progress.
- A registered tool and resource do not establish correct content, command semantics or whether the proposed plan covered the user's entire request. The model can still omit work. Keep checks separate. Explicit `Required` checklists still support narrative explanations and model-reported completion. For older in-progress free-text Studio plans use the original runtime. No migration is performed.

## Delivery and gates

1. Land separate test-first slices for planning, outcome, budget and retry, then presentation. Red, smallest change, focused green, refactor. Have a separate validation agent exercise each implemented feature and retest fixes. Keep architecture and style checks enabled.
2. Update runtime model-budgets, lightweight-task-plans, CLI help and examples, Desktop docs, and affected Evaluation scoring fixtures and mirrored skills. Search for old defaults and assumptions. No compatibility layer. Verify the latest Studio branch has landed or use its exact candidate commit for integration. Use a new runtime package version and exact consumer pins for coordinated testing. Run scripts/verify-workspace.ps1 -ReleaseChecks, package smoke and native UI checks. Use temporary candidate pins for CI. Coordinate Desktop integration with the current UI head before release.
3. Compare old and new builds on the same local Unsloth profile. Use fresh markers and five runs per build for each of plain reply, read, read then edit in a disposable folder, and a multi-step creation task. Include the earlier no-tools conversation as a separate case. Record exact answers, read receipts, plan calls, retries, output tokens, latency, stop and outcome. Target two calls and one read on the scripted simple path, zero extra plan calls. Force truncation deterministically with a fixture. Confirm no duplicate effects and no false Verified. Do not use actual taskbar changes. Compare baseline, 3A and 3B. Report model variance separately from deterministic test results. Fail the release for missing or duplicate effects, bypassed checks, lost evidence, budget overruns or a misleading success state. Investigate inaccurate model replies against captured test inputs before claiming a model fix.
4. Keep the slices independently reversible. A failed retry experiment must not block the simpler planning and classification fixes. Preserve existing sessions and use matching binaries for rollback.

## Results on the local 0.6.0 candidate

The benchmark used Unsloth Qwen4-35B-A3B-GGUF UD-IQ2_S with a 16,384-token window, 250,000-token run limit and Studio BeforeWork policy. Each case ran five times per build in fresh folders. The read followed an unrelated no-tools exchange. A strict pass required the exact answer after trimming, correct files and action order, successful read evidence where applicable and a completed run.

| Trial | Strict before → after | Model calls | Plan calls | Output tokens | Total seconds |
| --- | --- | --- | --- | --- | --- |
| Plain | 5 → 5 | 5 → 5 | 0 → 0 | 248 → 650 | 28 → 35 |
| Read | 1 → 5 | 22 → 10 | 11 → 0 | 3097 → 259 | 179 → 21 |
| Read then edit | 4 → 5 | 35 → 25 | 16 → 5 | 2921 → 830 | 229 → 91 |
| Ordered pair | 1 → 5 | 40 → 31 | 19 → 5 | 3773 → 1416 | 274 → 158 |
| Total | 11 → 20 | 102 → 71 | 46 → 10 | 10039 → 3155 | 710 → 306 |

Both builds produced the expected file effects in 20/20 trials. One baseline pair blocked after both writes. All 15 final marked operations matched distinct successful actions in order. Neither main run used retries. One separate read without prior conversation was exact on both builds, taking four calls before and two after. These are observations on one stochastic model under varying machine load.

An intermediate build failed three of eleven trials when the model interpreted empty optional-tool discovery as a read-only restriction. The next build lists available gated tools in create_plan and reminds the model when they appear. The comparison restarted from zero with fresh data.

The isolated retry experiment at an explicit 48-token cap rescued two individual truncations. Both variants answered 3/3 exactly. The retry variant took eight calls and 231 output tokens against six and 124. Keep 3A only. The extra attempt did not improve the overall pass rate. The normal workload never hit a length stop, so it cannot establish that a larger ceiling solves every long generation.

### Packaged Studio

Used the existing profile, Temp project and Unsloth in a new chat. A no-tools answer took one call. The follow-up returned the unseen marker in two calls with one read. The edit changed only the prefix once and added a read-back during review. The two-file request showed 0/2, then 1/2 after the first save, then 2/2 after the second. Checked both files and the saved action order. Both changes showed Unverified with no declared checks. The transcript activity count includes model and tool events separately from checklist steps.


### Review regressions

A first complete candidate passed 20/20. A repeat after fixing omitted root paths scored 19/20. The model blocked after two successful writes because it wanted a read-back. A prompt adjustment scored 20/20 on the four benchmark cases but still reproduced that block in a longer Studio conversation. The final comparison above includes permitted inspections during review, both before and after amendment. The cursor stays fixed during review. Missing changes still require amendment and declared commands still require authorization.

After reopening that same conversation, the model claimed it lacked tools on a subsequent request without making any call. No checklist was started. The identical prompt in a new chat started a plan, saved both files once, read both back and returned DONE. Studio showed 2 of 2 marked done and Unverified. The saved result survived Settings and chat switching. The five pre-existing conversations retained their original hashes. A direct answer can still be wrong. The harness has no independent description of intended operations until the model creates a plan or the caller declares checks.

### Follow-up on stale refusals

The failed turn had full access, zero denials and no tool calls. A previous assistant message described a temporary restriction. Before planning, the model had to infer future write access from the plan tool description. Replacing the refusal alone did not reliably change the first action in controlled replays.

Keep the transcript intact. On a follow-up before planning, show current tools and the plan tool's actual description immediately before the request. Derive both from enabled tools. Leave dispatch and approvals unchanged. Regression tests inspect outgoing requests for Project and ReadOnly. With the affected history, live first-action probes chose create_plan once in three attempts before the change and three times in three afterwards. These probes stopped before execution.

The packaged Studio retest used the original chat with both refusals retained. Unsloth Qwen4 planned, wrote each fresh file once in order, read both back and returned DONE. Studio showed 2 of 2 and Unverified because no checks were declared. Both files matched independently. A no-tools request took zero actions, followed by one successful read of an unseen marker. Earlier files and other conversations retained their hashes.
