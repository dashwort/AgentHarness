using System.Collections.Immutable;
using AgentHarness.Adapters.Security;
using AgentHarness.Domain;
using AgentHarness.Ports.Inbound;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Adapters.SessionStorage;

/// <summary>Adds the current task's optional instructions to the model context.</summary>
public sealed class TaskContext(IContextManager inner, SessionExtensions extensions, IToolRegistry? registry = null) : IContextManager
{
    /// <summary>Builds context with task extension guidance and bounded instructions.</summary>
    public Context Build(State state, ImmutableArray<Tool> available, int budget)
    {
        var names = registry?.Tools.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);

        string guide = Guide(available, names);

        string instructions = "";

        if (names == null || names.Contains(TaskToolNames.Read))
        {
            instructions = ReadInstructions();
        }

        string extra = guide;

        if (instructions.Length > 0)
        {
            extra += "\nTask instructions:\n" + instructions;
        }

        int reserve = TextBudget.Estimate(extra) + 10;

        var context = inner.Build(state, available, Math.Max(1, budget - reserve));

        var messages = context.Input.Messages;

        messages = messages.SetItem(0, messages[0] with
        {
            Text = messages[0].Text + guide
        });

        if (instructions.Length > 0)
        {
            messages = messages.Add(new("user", "Task instructions (subject to the original request and policy):\n" + instructions));
        }

        var input = context.Input with
        {
            Messages = messages
        };

        var result = context with
        {
            Input = input,
            Tokens = context.Tokens + reserve
        };

        return result;
    }

    private static string Guide(ImmutableArray<Tool> available, HashSet<string>? names)
    {
        var discovery = available.FirstOrDefault(t => t.Registration.Purpose == ToolPurpose.Discover);

        if (names == null || discovery == null)
        {
            return "";
        }

        string guide = "";

        if (names.Contains(TaskToolNames.Write))
        {
            guide += $"\nUse {discovery.Name} for task extensions. Use task_write to save task files.";
        }

        return guide;
    }

    private string ReadInstructions()
    {
        string path = Paths.Inside(extensions.Root, "instructions.md");

        if (!File.Exists(path))
        {
            return "";
        }

        using var reader = File.OpenText(path);

        char[] buffer = new char[8000];

        int count = reader.ReadBlock(buffer, 0, buffer.Length);

        string instructions = new(buffer, 0, count);

        return instructions;
    }
}
