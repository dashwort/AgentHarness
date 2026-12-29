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

## Related projects

- [Studio](https://github.com/dashwort/AgentHarness.Desktop): Windows desktop app.
- [Evaluation](https://github.com/dashwort/AgentHarness.Evaluation): evaluation tools.
- [DotNetStyle](https://github.com/dashwort/DotNetStyle): build-time readability checks.

AgentHarness can run commands with host permissions. Choose the appropriate access level and use a dedicated workspace. Keep session data and credentials private.
