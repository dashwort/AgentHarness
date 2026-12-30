# Coordinated release verification

Keep AgentHarness, AgentHarness.Desktop, AgentHarness.Evaluation and DotNetStyle as sibling Git checkouts. Use Windows x64, PowerShell 7, the SDK in each `global.json` and Python 3.10 or later. Run from AgentHarness.

```powershell
./scripts/test-workspace-contract.ps1
./scripts/verify-workspace.ps1 -PreflightOnly
./scripts/verify-workspace.ps1 -ReleaseChecks
```

Preflight checks the actual SDK and exact package pins. The full run builds all four solutions in Release, checks compiled references, runs the tests, packs the dependencies into a temporary local feed and runs the offline embedding example. `-ReleaseChecks` also verifies the Studio archive, packaged Evaluation tool, CLI help and Python tests. The native UI smoke test uses the separate interactive Studio workflow.

## Release sequence

1. Choose a new runtime version and set each consumer's `HarnessVersion` to that exact version. Keep the prior packages and untouched sessions available for rollback.
2. Push reviewed candidate branches in the four repositories. In each repository concerned, set Actions variables for changed siblings to their full candidate commit IDs. Use `RUNTIME_CANDIDATE_SHA`, `STUDIO_CANDIDATE_SHA`, `EVALUATION_CANDIDATE_SHA` and `STYLE_CANDIDATE_SHA`. Unset variables select the sibling's main branch as resolved at checkout. The initiating repository always uses the event commit. For private siblings, supply read-only checkout access through `WORKSPACE_READ_TOKEN`.
3. Require CI jobs `workspace` and `verify` on protected branches. Enable code owner review of the paths in `.github/CODEOWNERS`. These settings live on GitHub. A repository checkout alone cannot enable branch protection. Rerun the checks when any selected commit changes.
4. Each `workspace` job uses `-Locked -ReleaseChecks`. Locked mode rejects dirty checkouts, mismatched expected commits and revision changes during verification. CI records all four exact revisions, SDKs, package versions and package checksums in the `coordinated-candidate` artifact. Inspect `verified.json` before merging. Consumer pull requests restore from that isolated feed. The verifier exports no feed if any test or consumer build fails.
5. Merge the runtime first after its coordinated checks pass. Confirm the matching packages are available. Update the consumer jobs to use the released runtime commit and merge them with their exact pins. On main, ordinary consumer verification restores the released packages. The publication jobs require both checks and publish only the normal release artifacts. Clear the candidate variables once the main branches agree.

To reproduce a specific candidate locally, use fresh clean checkouts at the recorded revisions. The output directory must be new.

```powershell
$record = Get-Content ./verified.json -Raw | ConvertFrom-Json -AsHashtable
$pins = @{}
foreach ($name in $record.revisions.Keys) { $pins[$name] = $record.revisions[$name].commit }
./scripts/verify-workspace.ps1 -Locked -ExpectedRevisions $pins -ReleaseChecks -CandidateDirectory ../candidate-output
```

## Compatibility

The [synthetic samples](../scripts/fixtures/0.2.5) cover an old checkpoint, permissions, CLI result, Studio conversation, report and tape. Their paths, provider identity and input hash are placeholders. Keep old samples unchanged and add new ones alongside them. Runtime 0.5.0 accepts only `agentharness-run-v4`. Evaluation tape format 4 remains unchanged. Verify both files in a [v4 run](lightweight-task-plans.md#checkpoint-format) and check that inspection ignores uncommitted bytes. Test an interrupted append, a missing file and a changed committed record. Verify unsupported checkpoints, including v3, are rejected unchanged. Use the matching prior binaries to inspect older data. Never infer a successful check or replay an unresolved operation. Use a different checkpoint tag for incompatible state and version scoring and recordings separately. If a release fails, restore the prior client and runtime versions together and open only their original data. Run live model qualification separately from package verification.
