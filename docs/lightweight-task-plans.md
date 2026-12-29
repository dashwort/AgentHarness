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
