# Planning and evidence

A request chooses one of four planning modes.

- `None` runs without a persistent checklist.
- `Optional` is the Studio default for new turns. It allows direct tool calls and lets the agent start a checklist for remaining work.
- `BeforeWork` allows direct answers and inspections. Commands and edits require an active plan.
- `Required` requires a checklist even for a direct reply.

When a Studio chat continues, the model receives the prior conversation followed by a summary of current tools and the new request. Earlier assistant claims about missing tools describe previous turns. The current list comes from the enabled tools for this run. Planning leaves the host approval rules unchanged. Resuming a saved run keeps its original planning mode. The saved user request is unchanged.

To start tracking work in Studio, use `create_plan` with remaining operations in order. For example, after reading a file, send `{"steps":["edit_file notes.txt","read_file notes.txt"]}`. Each entry names a registered tool followed by its exact resource, such as a relative path or command. Use the tool name alone for tools without a resource field. Keep each entry within 240 characters and the whole plan within 20 steps. Avoid secrets in commands and plans.

An active Studio checklist advances automatically on a matching successful observation. A command needs exit code zero. Incidental reads are allowed. Changes and commands must match the current item. A tool result establishes that operation only. It cannot establish the quality of an edit or coverage of the request. Only `Required` uses narrative steps with manual `complete_step`, including explanations.

Optional planning rejects an exact repeat of a successful direct write or command when the same action appears on a later checklist in the same attempt. Outstanding declared checks can run again. This guard compares tool arguments and cannot identify equivalent commands written differently.

Use `amend_plan` to replace remaining items and `block_plan` to report a blocker. The cursor advances one item at a time. Amendments retain completed items. Studio keeps permitted inspections available during review, including after the single allowed amendment. Read-backs do not move the finished cursor. Missing changes require an amendment. During final review, the runner also allows outstanding declared commands with normal approval, even after an amendment or at the 20-step limit. A blocker is a structured operation with a reason. Text in an answer cannot set the blocker.

## Outcomes

The stop reason describes why the loop ended. The outcome describes what the runtime can establish. A direct answer or successful inspection with only successful controls and no checks is Answered. Changes, commands and failed inspections without declared checks are Unverified if the run completes. A completed checklist alone proves no command ran.

Use `Request.Requirements` to declare exact commands. The CLI accepts `--check "dotnet test"`. Studio reads one `/check command` per line at the beginning of the user's message. Attachments cannot declare checks. Requirements neither authorize nor execute commands.

**Verified** requires successful execution of every declared command with exit code zero on matching project inputs. A project write, unknown effect or undeclared command invalidates earlier checks. A missing check or unreliable observation gives **Partial**. A failed check gives **Failed**. An unresolved refusal or ambiguous action gives **Blocked**. Evaluate the scope of each command carefully. A launcher exiting successfully does not establish that a window appeared.

## What verification observes

The runtime fingerprints project paths and file contents immediately before and after each declared command. It checks once more before awarding Verified. A formatter that changes inputs invalidates its own pass and earlier checks. Run the commands again on the resulting files. No declared checks means no verification scans.

The `project-v1` scope includes dirty and untracked files. It skips `.git` entries and directories named `.hg`, `.svn`, `.vs`, `bin`, `obj` or `node_modules`. Linked, changing or unreadable inputs can prevent verification. The saved observations describe the original run. Offline inspection does not scan the current tree. These observations cannot cover external services, excluded outputs or changes reverted between scans.

## Private files and competing writers

Each run has a private `<state home>/runs/<id>/` directory. The CLI defaults to `~/.agentharness` and generates an ID unless you give `--id`. Studio creates a new ID per submitted turn under `%LOCALAPPDATA%\AgentHarness\Studio`. Keep state outside the project and protect it. The run folder can contain prompts, command output and private files. Back up the complete folder while the run is idle, including snapshots and any separate large outputs.

Use `task_write`, `task_list` and `task_read` when available for private notes under `extensions/`. These files are snapshotted for recovery and discarded on closure. They keep the usual permissions. A private write leaves project checks valid. Commands and project edits still use the selected workspace.

Cooperating hosts under the same OS account share a writer lease across state homes. After taking the session lease, the runner takes the project lease before the first potential project change and keeps it through the final checkpoint. The same directory, its parents and descendants conflict. On `WorkspaceBusy` the attempted action has no saved intent and has not executed. Resume after the writer finishes. Read-only runs and separate worktrees can proceed. Use canonical local paths. Windows rejects UNC and device paths for writer leases.

The lease does not control external editors, other users, detached processes or changes outside the project. MCP discovery launches a trusted process while composing the runtime, before the run lease applies.

## Resuming

A successful direct reply, verified result, ordinary unverified work or abandonment closes the run. Partial and failed checks retain the private files. A stopped attempt can have `Stop = Completed` while its outcome still needs work. Check `CanResume` and the allowed decisions before continuing.

Resume uses the original session ID, workspace, model and tool configuration. It preserves completed steps, historical evidence and cumulative budgets while resetting repetition tracking and check evidence for the new attempt. A direct reply that missed a check still requires planning before work under `BeforeWork`. A pending call prevents automatic replay. Inspect the workspace and use a recovery decision under the session lease. Retry is restricted to inspections. Reconcile records an operator explanation and consumes an action. It cannot create a successful check. Unblock clears a resolved blocker. Abandon closes the session. Extend raises an exhausted budget.

Run `inspect ID --state DIR` to read the saved plan, resume eligibility, current revision, pending operation and allowed decisions offline. For example, after checking the workspace, use the values from inspection in one of these commands. Supply your original model, permissions, workspace and state folder on resume.

```text
resume demo --revision 8 --decision budget-1 --add-turns 5
resume demo --revision 17 --operation OPERATION_ID --decision review-1 --recover Reconcile --explanation "Checked the resulting file"
resume demo --revision 21 --decision allow-1 --recover Unblock --explanation "Ready to review again"
```

Reuse a decision ID only to resubmit the exact same decision. Duplicate requests return the current checkpoint. A stale revision, a changed operation or a different decision with a used ID fails. Unblocking never approves a command or file change. Resuming starts a fresh verification scope. Run every declared check again. Incomplete, failed and blocked work returns a nonzero CLI exit code.

A task checkpoint refers to an immutable snapshot of its private files. If the working copy is damaged, inspect the checkpoint and use `--recover Repair --explanation "Restore committed task files"` with the decision arguments. This restores the validated snapshot and stops without resolving a pending operation. A broken snapshot prevents repair. Inspect before abandoning a session.

## Checkpoint format

Runtime 0.5.0 accepts only `agentharness-run-v4`. Keep both required files together, even when the history is empty.

- `checkpoint.json` holds the plan, budget, pending operation and other current state. Its byte count and SHA-256 select the committed part of the history.
- `history.jsonl` holds the saved messages, evidence and recovery decisions. A save with no additions leaves this file unchanged.

`trace.jsonl` contains diagnostics. Use `inspect` to determine what committed. After an interruption, a complete-looking history line may lie beyond the saved byte count. Readers ignore that tail and the next writer removes it before appending. A pending operation still needs review.

If one file is missing or validation fails, keep the originals intact. Check for earlier effects before starting a new run with a different ID. Use the matching older build for older files. The runtime rejects unsupported sessions without rewriting them. The `Repair` decision covers private task files only.
