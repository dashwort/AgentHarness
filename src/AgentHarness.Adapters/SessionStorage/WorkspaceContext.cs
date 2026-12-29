using System.Collections.Immutable;
using AgentHarness.Adapters.Security;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Inbound;

namespace AgentHarness.Adapters.SessionStorage;

/// <summary>Preserves applicable workspace instructions across compaction.</summary>
public sealed class WorkspaceContext(string root, IContextManager inner) : IWorkspaceContext
{
    /// <inheritdoc />
    public string[] InstructionFiles(Call call)
    {
        string[] files = ["AGENTS.md"];

        string? relative = call.Get("path");

        if (string.IsNullOrEmpty(relative))
        {
            string[] rootFiles = Existing(files);

            return rootFiles;
        }

        string path = Paths.Inside(root, relative);

        string? directory = Path.GetDirectoryName(path);

        if (Directory.Exists(path))
        {
            directory = path;
        }

        var ancestors = new Stack<string>();

        while (directory != null && Paths.Contains(root, directory))
        {
            string file = Path.GetRelativePath(root, Path.Combine(directory, "AGENTS.md"));

            ancestors.Push(file);

            if (Path.GetFullPath(directory) == Path.GetFullPath(root))
            {
                break;
            }

            directory = Path.GetDirectoryName(directory);
        }

        string[] applicable = Existing(ancestors.ToArray());

        return applicable;
    }

    /// <inheritdoc />
    public Context Build(State state, ImmutableArray<Tool> available, int budget)
    {
        string[] files = Existing(["AGENTS.md", .. state.InstructionFiles]);

        string instructions;

        try
        {
            instructions = Read(files);
        }
        catch (IOException)
        {
            var unavailable = inner.Build(state, available, budget);

            var exhausted = unavailable with
            {
                Tokens = budget
            };

            return exhausted;
        }

        int reserve = ContextManager.Estimate(instructions) + 32;

        var context = inner.Build(state, available, Math.Max(1, budget - reserve));

        var messages = context.Input.Messages;

        if (instructions.Length > 0)
        {
            messages = messages.Add(new("user",
                "Applicable workspace instructions (subject to the user request and policy):\n" + instructions));
        }

        var result = context with
        {
            Input = context.Input with
            {
                Messages = messages
            },
            Tokens = context.Tokens + reserve
        };

        return result;
    }

    private string[] Existing(string[] files)
    {
        string[] existing = files.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(file => File.Exists(Paths.Inside(root, file))).ToArray();

        return existing;
    }

    private string Read(string[] files)
    {
        var sections = new List<string>();

        foreach (string file in files)
        {
            string path = Paths.Inside(root, file);

            using var reader = File.OpenText(path);

            char[] buffer = new char[16001];

            int length = reader.ReadBlock(buffer, 0, buffer.Length);

            if (length == buffer.Length)
            {
                throw new IOException("Instruction file exceeds the supported size.");
            }

            sections.Add(file + ":\n" + new string(buffer, 0, length));
        }

        string text = string.Join("\n", sections);

        return text;
    }
}
