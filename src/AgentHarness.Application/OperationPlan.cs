using AgentHarness.Domain;

namespace AgentHarness.Application;

internal static class OperationPlan
{
    internal static void Validate(TaskPlan previous, TaskPlan plan, IReadOnlyList<Tool> tools)
    {
        var created = new HashSet<string>(StringComparer.Ordinal);

        string? last = null;

        foreach (var step in plan.Items)
        {
            var tool = Resolve(step, tools);

            bool duplicate = tool.Registration.Purpose == ToolPurpose.Create && !created.Add(step);

            if (step == last || duplicate)
            {
                throw new ArgumentException("Do not repeat steps. Keep only unfinished work.");
            }

            last = step;
        }

        if (HasWork(previous, tools) && !HasWork(plan, tools))
        {
            throw new ArgumentException("Keep unfinished changes or commands. If blocked use block_plan.");
        }
    }

    private static bool HasWork(TaskPlan plan, IReadOnlyList<Tool> tools)
    {
        bool work = plan.Items.Skip(plan.Cursor).Any(step => Resolve(step, tools).Effect != ToolEffect.Inspect);

        return work;
    }

    private static Tool Resolve(string step, IReadOnlyList<Tool> tools)
    {
        var parts = step.Split(' ', 2);

        var tool = tools.FirstOrDefault(candidate => candidate.Name == parts[0]);

        if (tool == null || tool.Effect == ToolEffect.Control || tool.Registration.Purpose == ToolPurpose.Discover)
        {
            throw new ArgumentException("Use an enabled operation followed by its exact path or command.");
        }

        bool target = tool.Registration.ResourceField != null;

        if (target != (parts.Length == 2) || step.StartsWith(parts[0] + "  ", StringComparison.Ordinal))
        {
            throw new ArgumentException("Supply the exact resource after the tool name.");
        }

        return tool;
    }

    internal static bool RepeatsDirectAction(State state)
    {
        if (state.Request.Planning != PlanningMode.Optional || state.PendingOperation?.Effect is not (ToolEffect.Write or ToolEffect.Command))
        {
            return false;
        }

        var pending = state.PendingOperation;

        if (pending.Effect == ToolEffect.Command && CompletionEvaluator.Outstanding(state).Any(check => check.Command == pending.Resource))
        {
            return false;
        }

        bool repeated = false;

        foreach (var prior in state.Evidence.Skip(state.EvidenceStart))
        {
            if (prior.Result != ToolResultCode.Success || prior.Denied)
            {
                continue;
            }

            if (prior.Capability == nameof(ToolPurpose.Plan))
            {
                return repeated;
            }

            bool succeeded = prior.Effect != ToolEffect.Command || prior.ExitCode == 0;

            if (succeeded && prior.ActionKey == state.LastAction)
            {
                repeated = true;
            }
        }

        return false;
    }

    internal static bool Allows(State state, Tool? tool)
    {
        if (!state.Request.Planning.TracksOperations() || state.Plan is not { Reviewing: false, Items.Length: > 0 } plan)
        {
            return true;
        }

        bool allowed = tool == null || tool.Effect == ToolEffect.Inspect ||
            Matches(plan, tool.Name, state.PendingOperation?.Resource);

        return allowed;
    }

    internal static TaskPlan? Advance(State state)
    {
        if (!state.Request.Planning.TracksOperations() || state.Plan is not { Reviewing: false, Items.Length: > 0 } plan)
        {
            return null;
        }

        var item = state.Evidence[^1];

        if (item.Result != ToolResultCode.Success || item.Effect == ToolEffect.Control || item.Denied)
        {
            return null;
        }

        if (item.Effect == ToolEffect.Command && item.ExitCode != 0)
        {
            return null;
        }

        if (!Matches(plan, item.Tool, item.Resource))
        {
            return null;
        }

        var advanced = plan with
        {
            Cursor = plan.Cursor + 1
        };

        return advanced;
    }

    private static bool Matches(TaskPlan plan, string name, string? resource)
    {
        var operation = name;

        if (resource != null)
        {
            operation += " " + resource;
        }

        bool matches = operation == plan.Items[plan.Cursor];

        return matches;
    }
}
