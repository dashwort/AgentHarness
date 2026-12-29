# AgentHarness

A local .NET 10 agent runtime for Windows, Linux and macOS. Run the CLI from this checkout or compose the same runner in a host application. The core library depends only on .NET.

## Other projects

[Studio](https://github.com/dashwort/AgentHarness.Desktop) hosts the Windows app.
[Evaluation](https://github.com/dashwort/AgentHarness.Evaluation) provides agentharness-eval.


## Build and release

Use the .NET SDK in global.json and a full checkout. Open a pull request against main.
The required verify job builds and tests the solution. Nerdbank.GitVersioning
calculates the release version from version.json and Git history on main.

Configure [GitHub Packages](https://docs.github.com/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry)
for the github source in NuGet.Config. Use a classic token with read:packages in your user credential store.
Run dotnet restore and dotnet test -c Release --no-restore.

Reference AgentHarness.Adapters to use the built-in providers and tools.
It depends on AgentHarness.Core, which can also be used alone.
## Task checklists

Studio enables a [per-request checklist](https://github.com/dashwort/AgentHarness.Desktop/blob/main/docs/desktop.md#task-checklist). Embedded hosts opt in with `Request.RequirePlan`. The runner offers `create_plan` for a list of plain text steps, `complete_step` to advance once and `amend_plan` to replace the unfinished items. The final answer doubles as a review of recorded results, with at most one recovery round. The CLI default stays plan-free.

## Readability checks

[DotNetStyle](https://github.com/dashwort/DotNetStyle) enforces readability on build. Architecture tests run with dotnet test.

| Build error | How to fix it |
| --- | --- |
| CS1591 | Document each externally visible production type and member with XML comments. Use `<inheritdoc/>` for a shared contract. |
| AH001 | Give each type its own matching file, including interfaces, records, enums and nested types. Top-level startup statements can live in Program.cs. |
| AH002, CA1502 | Keep each method within 30 code lines and a maximum cyclomatic complexity of 17. Comments, blank lines and standalone braces are free. |
| AH003, AH004 | Use at most three predicates. Name mixed AND/OR conditions. Keep ternaries to one simple test and two values, with no calls or nesting. |
| AH005, AH006 | Limit control flow to three levels. Separate methods with one blank line. |
| AH010 | Leave exactly one blank line between statements in a block or switch section. |
| AH011 | Put every if and else body in a multi-line block with braces. Else-if chains are allowed. |
| AH012 | Assign calls, calculations, awaits and other complex return expressions to a variable first. Return names, literals or simple member access directly. This also applies to expression-bodied methods and local functions. |
| IDE0055, IDE0011 | Use four spaces, one statement per line and braces on separate lines, including guard clauses. |
| IDE1006, IDE0044 | Prefix interfaces with I and private instance fields with an underscore. Make fields readonly where possible. |
| AH007–AH009 | Put Core types under Domain/ or Application/ and interfaces under Ports/Inbound/ or Ports/Outbound/. Implement outbound ports in the appropriate Adapters folders. Keep the CLI responsible for wiring. |

Core cannot reference another runtime project. The analyzer flags common file, network and process APIs in Core. The CLI calls inbound ports. Application code calls outbound ports for external services.

## Start in PowerShell

```powershell
dotnet build
dotnet test --no-build
$cli = 'src/AgentHarness.Cli'
dotnet run --project $cli -- --help
dotnet run --project $cli -- tools list
dotnet run --project $cli -- skills list
dotnet run --project $cli -- models list
dotnet run --project $cli -- run 'Read README.md and identify the test command' --provider ollama --model qwen3.5:9b --json
```

Studio defaults to local Ollama at http://localhost:11434. It selects the only available chat model or prompts you to choose. Install missing models from Settings. Each connection sends the objective and selected tool outputs to its server. Use `--text-only` for a provider without tool schemas and `--no-stream` for ordinary JSON responses.

Studio and the CLI share [provider settings](https://github.com/dashwort/AgentHarness.Desktop/blob/main/docs/desktop.md#provider-settings). Pass `--provider`, `--endpoint` and `--model` to override them. Run `dotnet run --project $cli -- models list` to see the available models. When several models are available and there’s no saved choice, supply `--model`.

## Configuration and permissions

Pass `--config examples/workspace.json` to load the sample settings. CLI arguments override JSON keys. Choose a dedicated directory with `--workspace` and keep private state outside it with `--state`. Use `--id` for a specific new session. Resume with the same model, workspace and permissions. A pending action prevents resume with exit 3. Completed sessions return the stored answer.

| Access | Behavior |
|---|---|
| ReadOnly | Read, list and search project files. |
| Project | Create and edit project files. Each host command needs fresh approval. |
| FullAccess | Run host commands without approval. Select this explicitly. |

File tools use project-relative paths and reject link escapes and protected writes. `write_file` creates files only. Use `edit_file` for a unique exact replacement. Enable file review in Studio when needed. A dedicated workspace without concurrent untrusted writers is recommended.

```powershell
dotnet run --project $cli -- run "Read README.md" --access ReadOnly --workspace D:\Project
dotnet run --project $cli -- run "Fix the failing test" --access Project --workspace D:\\Project
dotnet run --project $cli -- run "Run the tests" --access FullAccess --workspace D:\\Project
```

Project command approval shows the complete command, shell and folder. Type the displayed one-time code to run it. Any other answer denies it. Redirected input or prompt output hides `run_command`. Use `--no-commands` to disable commands or `--review-files` to review file changes. Commands require PowerShell 7 on Windows or `/bin/sh` on Unix.

Approved commands and their children have your host permissions, including access outside the project and to the network. The runner attempts to stop the process tree on cancellation or timeout. The CLI keeps its 30-second command timeout. [Studio](https://github.com/dashwort/AgentHarness.Desktop/blob/main/docs/desktop.md) defaults to 20 minutes per command and 60 minutes per run, both configurable. Detached processes can survive. FullAccess has the same host rights without per-command approval.

The CLI accepts a standalone MCP executable through `--mcp` in FullAccess. Embedded hosts can register handlers through HostTool with `AllowInFullAccess: true`. Selecting a remote model sends prompts and selected tool results to that provider.

Legacy project settings are migrated with their restrictions preserved. Workspace and Unattended settings keep commands disabled. Ask and Interactive retain file review. Select Project to enable command requests. Original settings are backed up when migrated.

Use --turns, --actions, --tokens, --seconds, --retries, --repeats and --context to bound execution. Set --input-price and --output-price in currency units per million tokens to calculate cost. Without rates the cost is unknown and an explicit cost cap fails closed. Provider usage is authoritative when supplied. Otherwise token counts are estimates. An in-flight request can exceed an estimated token or price limit before the runner checks its usage. Exit codes and option names appear in --help.

## Skills and discovery

The first model request carries the permitted core tools. Project and FullAccess include editing and commands when available. Optional tools and skills can be found with `search_tools`. Large outputs have a retrieval ID. Use `get_output` with offset and limit to page through them.

Bundled skills are copied beside the CLI. User skills are read from ~/.agentharness/skills and ~/.agents/skills. Enable --trust-project to include workspace .agents/skills. Later roots override earlier entries by name. A folder contains SKILL.md with YAML name and description and optional resources. Catalog discovery reads metadata. load_skill reads the selected document or a relative resource. See [the authoring skill](skills/skill-creation/SKILL.md).

## Sessions and embedding

The session store writes an atomic checkpoint before and after each action. A session lock serializes access. JSONL events omit streamed text. Checkpoints, tool outputs and benchmark files contain raw private data. Keep these directories private and outside Git. Use [the embedding example](examples/embedding.md) to supply alternative ports. [Evaluation guide](https://github.com/dashwort/AgentHarness.Evaluation/blob/main/benchmarks/README.md) covers live runs and replay, reports and target interpretation.


## Temporary task extensions

Each CLI run can use `task_write`, `task_read` and `task_list` to keep temporary files outside the workspace. Discover these tools with `search_tools` and the query `task extensions`. The agent can update `instructions.md` between turns.

The workspace and private state directories must be separate. A resumed session checks the extension contents before continuing. A completed session discards its extensions and keeps the answer and workspace outputs. An interrupted pending action still requires review before it can be repeated.

The CLI protects the installation directory and configured skill roots from file tool writes. Development builds also protect source, skills, tests, evaluation, benchmarks and build files under the framework, Desktop or Evaluation solution above the running binary. Skill roots and their ancestors must be real directories. Symbolic links and junctions cause startup to fail. Embedded hosts can pass skill roots through the `Policy` constructor’s `protectedRoots` option.

The runner holds the session lease while opening, checking and discarding task files. If cleanup was interrupted after completion, the next resume or duplicate run retries cleanup. A duplicate run keeps the existing checkpoint.

Host commands can modify protected files and access the network. Use a separate OS account or external sandbox when host access is unsuitable.

### Model budgets

The CLI uses a bundled snapshot of text-model limits from [Models.dev](https://models.dev/). Known model IDs receive a window and output budget; unknown IDs use conservative defaults. The catalog covers listed models with published limits and is not guaranteed to include every release. Output presets are capped at 16,384 tokens per turn.

Override with `--window`, `--context`, `--output`, `--tool-chars`, `--compact-at` and `--compact-to`. Compaction starts at the first percentage and retains recent history up to the second percentage when possible. Values must satisfy 0 < compact-to < compact-at <= 100. Use `--model-profile FILE` for a JSON object with Window, Output, ToolChars, CompactAt and CompactTo fields. CLI flags take precedence.
