# Planning and evidence

A request chooses one of three planning modes.

- `None` runs without a persistent checklist.
- `BeforeWork` lets Studio answer an ordinary question in one turn. A tool task can inspect the workspace before planning. Commands and edits require an active plan.
- `Required` requires a checklist even for a direct reply.

The provider uses `create_plan`, `complete_step`, `amend_plan` and `block_plan`. The cursor advances one item at a time. Amendments retain completed items. Final review can add missing work once. A blocker is a structured operation with a reason. Text in an answer cannot set the blocker.

## Outcomes

The stop reason describes why the loop ended. The outcome describes what the runtime can establish. A direct answer is Answered. Tool work without declared checks is Unverified. A completed checklist alone proves no command ran.

Use `Request.Requirements` to declare exact commands. The CLI accepts `--check "dotnet test"`. Studio reads one `/check command` per line at the beginning of the user's message. Attachments cannot declare checks. Requirements neither authorize nor execute commands.

Verified requires successful evidence for every declared check with exit code zero. A later write, unknown effect or undeclared command invalidates earlier results. A missing check is Partial. A failed check is Failed. An unresolved refusal or ambiguous action is Blocked. Evaluate the scope of each command carefully. A launcher exiting successfully does not establish that a window appeared.

## Resuming

Resume uses the original session ID, workspace, model and tool configuration. A pending call prevents automatic replay. Inspect the workspace and use a recovery decision under the session lease. Retry is restricted to inspections. Reconcile records an operator explanation and consumes an action. It cannot create a successful check. Unblock clears a resolved blocker. Abandon closes the session. Extend raises an exhausted budget.

Run `inspect ID --state DIR` to read the current revision, operation and allowed decisions offline. For example, after checking the workspace, use the values from inspection in one of these commands. Supply your original model, permissions, workspace and state folder on resume.

```text
resume demo --revision 8 --decision budget-1 --add-turns 5
resume demo --revision 17 --operation OPERATION_ID --decision review-1 --recover Reconcile --explanation "Checked the resulting file"
resume demo --revision 21 --decision allow-1 --recover Unblock --explanation "Ready to review again"
```

Reuse a decision ID only to resubmit the exact same decision. Duplicate requests return the current checkpoint. A stale revision, a changed operation or a different decision with a used ID fails. Unblocking never approves a command or file change. Resuming starts a fresh verification scope. Run every declared check again. Incomplete, failed and blocked work returns a nonzero CLI exit code.

A task checkpoint refers to an immutable snapshot of its private files. If the working copy is damaged, inspect the checkpoint and use `--recover Repair --explanation "Restore committed task files"` with the decision arguments. This restores the validated snapshot and stops without resolving a pending operation. A broken snapshot prevents repair. Inspect before abandoning a session.

Version 0.3.0 writes `agentharness-run-v2`. Known `agentharness-run` checkpoints are read-only. Use `migrate OLD_ID --to NEW_ID` only for closed direct answers with no actions, checks, plans or recoveries. This creates a separate terminal record and leaves the original untouched. Keep older packages with their original data for rollback.
