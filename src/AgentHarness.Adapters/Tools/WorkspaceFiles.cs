using AgentHarness.Protocol;
using System.Text;
using AgentHarness.Domain;
using AgentHarness.Adapters.Security;

namespace AgentHarness.Adapters.Tools;

internal sealed class WorkspaceFiles(string root, bool canEdit)
{
    internal async Task<Output> Write(Call call, string path, CancellationToken token)
    {
        if (call.Name == BuiltinToolNames.WriteFile)
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                var collision = ExistingFile();

                return collision;
            }

            var created = await SaveFile(path, call.Require("content"), null, token);

            return created;
        }

        string prior = await File.ReadAllTextAsync(path, token);

        string old = call.Require("old");

        int first = prior.IndexOf(old, StringComparison.Ordinal);

        bool invalid = old.Length == 0 || first < 0 || first != prior.LastIndexOf(old, StringComparison.Ordinal);

        if (invalid)
        {
            var stale = new Output("Old text must match exactly once. Use read_file to read the file again.", OutputKind.Failure)
            {
                StaleEdit = true
            };

            return stale;
        }

        string text = prior.Replace(old, call.Require("new"), StringComparison.Ordinal);

        var saved = await SaveFile(path, text, prior, token);

        return saved;
    }

    internal Output ExistingFile()
    {
        string message = "File already exists. Use edit_file to change it.";

        if (!canEdit)
        {
            message = "File already exists. Editing is unavailable.";
        }

        var collision = new Output(message, OutputKind.Failure);

        return collision;
    }

    private async Task<Output> SaveFile(string path, string text, string? prior, CancellationToken token)
    {
        var directory = Directory.CreateDirectory(Path.GetDirectoryName(path)!).FullName;

        var temp = Path.Combine(directory, Guid.NewGuid() + ".tmp");

        try
        {
            await File.WriteAllTextAsync(temp, text, token);

            Paths.Inside(root, Path.GetRelativePath(root, path));

            if (prior != null && prior != await File.ReadAllTextAsync(path, token))
            {
                var changed = new Output("File changed. Use read_file to read the file again.", OutputKind.Failure);

                return changed;
            }

            File.Move(temp, path, overwrite: prior != null);
        }
        catch (IOException error) when (prior == null && IsCollision(error))
        {
            var collision = ExistingFile();

            return collision;
        }
        finally
        {
            File.Delete(temp);
        }

        var savedOutput = new Output($"Saved {text.Length} characters.");

        return savedOutput;
    }

    private static bool IsCollision(IOException error)
    {
        bool collision = (error.HResult & 0xffff) is 17 or 80 or 183;

        return collision;
    }

    internal async Task<Output> Search(string directory, string query, CancellationToken token)
    {
        var text = new StringBuilder();

        var matches = new List<SearchMatch>();

        if (File.Exists(directory))
        {
            await SearchFile(text, matches, directory, query, token);

            var fileResult = SearchOutput(text, matches);

            return fileResult;
        }

        var pending = new Stack<string>([directory]);

        while (pending.TryPop(out var current))
        {
            foreach (var child in Paths.Entries(root, current).Order(StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();

                if (Directory.Exists(child))
                {
                    pending.Push(child);

                    continue;
                }

                if (new FileInfo(child).Length >= 2_000_000)
                {
                    continue;
                }

                await SearchFile(text, matches, child, query, token);

                if (text.Length > 64000)
                {
                    var partial = SearchOutput(text, matches);

                    return partial;
                }
            }
        }

        var searchResult = SearchOutput(text, matches);

        return searchResult;
    }

    private static Output SearchOutput(StringBuilder text, List<SearchMatch> matches)
    {
        var output = new Output(text.ToString())
        {
            Matches = [.. matches]
        };

        return output;
    }

    private async Task SearchFile(StringBuilder text, List<SearchMatch> matches, string child, string query, CancellationToken token)
    {
        int number = 0;

        await foreach (var line in File.ReadLinesAsync(child, token))
        {
            number++;

            if (line.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                var path = Path.GetRelativePath(root, child);

                var hit = TextBudget.Clip(line, 64000);

                text.AppendLine($"{path}:{number}:{hit}");

                matches.Add(new(path, number, hit));
            }

            if (text.Length > 64000)
            {
                break;
            }
        }
    }

    internal Output ListDirectory(Call call)
    {
        var entries = Paths.Entries(root, PathFor(call)).Select(FormatEntry).Order(StringComparer.Ordinal);

        var listDirectoryResult = new Output(string.Join("\n", entries));

        return listDirectoryResult;
    }

    private string FormatEntry(string path)
    {
        var entry = Path.GetRelativePath(root, path);

        if (Directory.Exists(path))
        {
            entry += "/";
        }

        return entry;
    }

    internal string PathFor(Call call)
    {
        var pathForResult = Paths.Inside(root, call.Get("path") ?? ".");

        return pathForResult;
    }
}
