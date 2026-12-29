# Agent guidance

- Keep changes focused and preserve existing behavior unless the task requires a change.
- Use the .NET SDK specified in `global.json` and follow the repository's build and readability rules.
- For behavior changes, write a focused failing test first, implement the change, and run the relevant tests.
- Run `dotnet build` and `dotnet test --no-build` when appropriate. Report any checks you could not run.
- Keep credentials and private session data out of the repository.
- Preserve the bundled scripts and skills unless the task explicitly changes them.
