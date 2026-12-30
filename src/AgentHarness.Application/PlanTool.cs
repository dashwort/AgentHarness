using System.Collections.Immutable;
using AgentHarness.Domain;

namespace AgentHarness.Application;

internal static class PlanTool
{
    private const string Schema = """{"type":"object","properties":{"steps":{"type":"array","items":{"type":"string"}}},"required":["steps"]}""";

    private static readonly Tool Block = new(BuiltinToolNames.BlockPlan, "Stop and explain what prevents further work.",
        """{"type":"object","properties":{"reason":{"type":"string"}},"required":["reason"]}""");

    private static readonly Tool Create = new(BuiltinToolNames.CreatePlan, "List deliverables in order. Use a single step for one outcome. The first starts automatically.", Schema);

    private static readonly Tool Complete = new(BuiltinToolNames.CompleteStep, "Finish only the current step after doing the work. Advance automatically.");

    private static readonly Tool Amend = new(BuiltinToolNames.AmendPlan, "Replace unfinished steps only. During review add missing work.", Schema);

    internal static ImmutableArray<Tool> Visible(TaskPlan plan, ImmutableArray<Tool> tools)
    {
        if (plan.Reviewing)
        {
            ImmutableArray<Tool> review = [Block];

            if (!plan.Recovered)
            {
                review = [Amend, Block];
            }

            return review;
        }

        if (plan.Items.Length == 0)
        {
            ImmutableArray<Tool> initial = [Create, Block, .. tools.Where(t => t.Effect == ToolEffect.Inspect)];

            return initial;
        }

        ImmutableArray<Tool> working = [.. tools, Complete, Amend, Block];

        return working;
    }

    internal static bool IsBlock(string name)
    {
        bool block = name == BuiltinToolNames.BlockPlan;

        return block;
    }

    internal static bool IsPlan(string name)
    {
        bool planning = name is BuiltinToolNames.CreatePlan or BuiltinToolNames.CompleteStep or BuiltinToolNames.AmendPlan;

        bool control = planning || name == BuiltinToolNames.BlockPlan;

        return control;
    }
}
