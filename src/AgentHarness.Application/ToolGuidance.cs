using AgentHarness.Domain;
using System.Collections.Immutable;

namespace AgentHarness.Application;

internal static class ToolGuidance
{
    internal static Message CurrentRequest(State state, ImmutableArray<Tool> tools, Message objective)
    {
        bool initial = state.Request.Planning == PlanningMode.BeforeWork && state.Plan is { Items.Length: 0 };

        bool optional = state.Request.Planning == PlanningMode.Optional && state.Plan == null;

        if (state.Request.Conversation.IsEmpty || !(initial || optional))
        {
            return objective;
        }

        var create = tools.FirstOrDefault(tool => tool.Registration.Purpose == ToolPurpose.Plan);

        if (create == null)
        {
            return objective;
        }

        var names = tools.Where(HasSafeName).Select(tool => tool.Name);

        var guidance = create.Description;

        if (optional)
        {
            guidance = PermissionsFor(tools);
        }

        string current = "New turn. Earlier assistant statements about tool availability apply only to earlier turns. " +
            "Respect user instructions and approvals. Available now: " + string.Join(", ", names) + ". " +
            guidance + "\n\nCurrent request:\n" + objective.Text;

        var request = new Message("user", current);

        return request;
    }

    internal static string PermissionsFor(ImmutableArray<Tool> tools)
    {
        string facts = "Use tools directly for simple tasks. Planning is optional and grants no permissions. " +
            "For capability questions describe available tools without calling them.";

        var command = tools.FirstOrDefault(t => HasSafeName(t) && t.Registration.Purpose == ToolPurpose.Execute);

        if (command != null)
        {
            facts += " Use " + command.Name + " to query live system facts. For local time, query and report the UTC offset too.";

            facts += command.Registration.Approval switch
            {
                ToolApproval.Host => " Commands run without user approval.",
                ToolApproval.ReviewCommand => " Each command needs user approval.",
                _ => ""
            };
        }

        if (tools.Any(t => t.Registration.Approval == ToolApproval.ReviewFile))
        {
            facts += " File changes need user approval.";
        }

        return facts;
    }

    internal static bool HasSafeName(Tool tool)
    {
        bool safe = tool.Name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

        return safe;
    }

    internal static string CapabilitiesFor(ImmutableArray<Tool> tools)
    {
        var registered = tools.Where(HasSafeName).ToArray();

        string message = "\nAvailable this step: " + string.Join(", ", registered.Select(t => t.Name)) + ".";

        message += Guidance(registered);

        message += " If blocked, stop repeating the action. Report what succeeded, the restriction and what remains.";

        return message;
    }

    private static string Guidance(Tool[] tools)
    {
        string guide = " Use one tool at a time.";

        var reader = tools.FirstOrDefault(t => t.Registration.Purpose == ToolPurpose.Read);

        if (reader != null)
        {
            guide = $" Read every input with {reader.Name} at the requested step. Follow references to their targets.";

            if (reader.Registration.IndependentRead)
            {
                guide += $" Group independent {reader.Name} calls.";
            }
        }

        if (tools.FirstOrDefault(t => t.Registration.Purpose == ToolPurpose.Search) is Tool search)
        {
            guide += $" Use {search.Name} for text or symbol lookup. Omit path to search the project.";

            if (reader != null)
            {
                guide += $" Use {reader.Name} to read the matching file. Avoid searching each test name separately.";
            }
        }

        if (tools.FirstOrDefault(t => t.Registration.Purpose == ToolPurpose.Create) is Tool create)
        {
            guide += $" Use {create.Name} only to create a new file.";
        }

        if (tools.FirstOrDefault(t => t.Registration.Purpose == ToolPurpose.Edit) is Tool edit)
        {
            guide += $" Use {edit.Name} to replace one exact match. Read the file again if the match fails.";
        }

        if (tools.FirstOrDefault(t => t.Registration.Purpose == ToolPurpose.Discover) is Tool discover)
        {
            guide += $" Use {discover.Name} for optional tools.";
        }

        return guide;
    }
}
