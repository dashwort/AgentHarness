# Architecture boundaries

Core contains the domain, application logic and ports. Adapters implement outbound ports.
The CLI and chat host wire concrete services together. Desktop uses the chat host and
its permitted adapter dependencies.

## Checks

- Directory.Build.targets checks production project references and prevents external
  package references in Core. The build-time readability analyzer is allowed.
- ArchUnitNET checks dependency direction between Core, Adapters and Chat.
- Source boundary tests check Domain and Ports against forbidden Core layers. These
  tests use Roslyn symbols and source locations.
- Namespace layout tests check each type against its project and folder path.
  The CLI entry point stays in the global namespace.
- A source test limits construction of port adapters to the CLI wiring files and
  ChatAgentHost. It checks explicit and target-typed construction.
- The existing readability analyzer blocks direct infrastructure APIs in Core and
  outbound port implementations in Core.

Ports cannot depend on Application. Each session store must provide its own lease.

Run the checks with `dotnet test tests/AgentHarness.Enforcement.Tests`. The solution
test run in CI includes them. The pre-commit hook builds the staged snapshot and runs
the enforcement tests when the hook is enabled.

When a check fails, move external operations behind a Core port, implement the port
in Adapters and wire it at the host. Update the allowed project references only
when the architecture itself changes.

## Source layout

Use folders and matching namespaces for meaningful responsibilities. For example,
Core/Ports/Outbound uses AgentHarness.Core.Ports.Outbound and Adapters/Tools
uses AgentHarness.Adapters.Tools. Desktop XAML classes and their directly bound
text helper stay in the root namespace. Other desktop types are grouped by role.

Moving a public type changes its C# name. Keep wire IDs, resource names and saved
session identities stable when moving types. Built-in model identities are checked
by focused tests where they depend on the old name.
