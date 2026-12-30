# AgentHarness

AgentHarness is a local .NET 10 agent runtime for Windows, Linux and macOS. It includes a CLI, core library, adapters, and bundled skills.

## Get started

Install the .NET SDK specified in `global.json`. Restore dependencies using the sources in `NuGet.Config`; the GitHub Packages source requires access to the package feed.

```powershell
dotnet restore
dotnet build
dotnet test --no-build
dotnet run --project src/AgentHarness.Cli -- --help
```

Use `tools list`, `skills list`, or `models list` after `--` to explore the CLI. The `examples` folder contains sample configuration and embedding guidance.

## Local package verification

With DotNetStyle, AgentHarness, AgentHarness.Desktop and AgentHarness.Evaluation checked out as sibling folders, run `./scripts/verify-workspace.ps1` in PowerShell 7. It uses a temporary NuGet feed and a fresh package cache, builds the four repositories in Release, runs their tests and executes the offline embedding sample. Use Windows x64 to include the native Studio build. Local packages use the release version. The build uses the package pins committed in each consumer so a stale pin fails verification. No packages are published.

## Checks and recovery

Start a task with `--check "dotnet test"` to require a successful result for that exact command. A normal reply needs no checklist. Successful inspection alone counts as an answer. Changes and commands without requested checks are labelled Unverified. The CLI exits unsuccessfully when a required check is missing or fails.

Verification requires matching project inputs before and after each check and at completion. A missing or failed check keeps the run open. Use `inspect ID` to see the saved plan and recovery choices. If the run can resume, use `resume ID` with the same workspace, model and permissions. Each attempt needs fresh checks.

Runtime 0.6.0 reads only `agentharness-run-v4` sessions. Keep `checkpoint.json` and `history.jsonl` together in the private run folder. Use the matching older build for older data. The [recovery guide](docs/lightweight-task-plans.md) covers private run folders, project locks, verification scope and resolving uncertain commands.

See [planning and evidence](docs/lightweight-task-plans.md), [architecture boundaries](docs/architecture-boundaries.md) and [embedding the runtime](examples/embedding.md).

## Related projects

- [Studio](https://github.com/dashwort/AgentHarness.Desktop): Windows desktop app.
- [Evaluation](https://github.com/dashwort/AgentHarness.Evaluation): evaluation tools.
- [DotNetStyle](https://github.com/dashwort/DotNetStyle): build-time readability checks.

AgentHarness can run commands with host permissions. Choose the appropriate access level and use a dedicated workspace. Keep session data and credentials private.
