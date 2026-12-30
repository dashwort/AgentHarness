using System.Collections.Immutable;
using AgentHarness.Domain;

namespace AgentHarness.Application;

internal static class PlanTool
{
    private const string Schema = """{"type":"object","properties":{"steps":{"type":"array","items":{"type":"string"}}},"required":["steps"]}""";

    private static readonly Tool Block = new(BuiltinToolNames.BlockPlan, "Stop and explain what prevents further work.",
        """{"type":"object","properties":{"reason":{"type":"string"}},"required":["reason"]}""");

    private static readonly Tool Create = new(BuiltinToolNames.CreatePlan, "List deliverables in order. Use a single step for one outcome. The first starts automatically.", Schema);

    private static Tool CreateOperations(ImmutableArray<Tool> tools)
    {
        var gated = tools.Where(ToolGuidance.HasSafeName).Where(tool => tool.Effect != ToolEffect.Inspect)
            .Select(tool => tool.Name).ToArray();

        string access = "No additional tools become available after create_plan.";

        if (gated.Length > 0)
        {
            access = "For changes or commands call create_plan first. Available after create_plan: " + string.Join(", ", gated) + ".";
        }

        var writer = tools.FirstOrDefault(tool => tool.Registration.Purpose == ToolPurpose.Create);

        if (writer != null && gated.Contains(writer.Name))
        {
            access += " Example: {\"steps\":[\"" + writer.Name + " notes.txt\"]}.";
        }

        var create = new Tool(BuiltinToolNames.CreatePlan, access + " " + Operations, Schema)
        {
            Registration = new(Purpose: ToolPurpose.Plan)
        };

        return create;
    }

    private const string Operations = "Use exact tool_name followed by a space and its exact relative path or command. " +
        "Success advances automatically. No reporting step.";

    internal static readonly Tool Optional = new Tool(BuiltinToolNames.CreatePlan,
        "Optional checklist for multiple dependent operations. Only include remaining work. " + Operations, Schema)
    {
        Registration = new(Purpose: ToolPurpose.Plan)
    };

    private static readonly Tool Complete = new(BuiltinToolNames.CompleteStep, "Finish only the current step after doing the work. Advance automatically.");

    private static readonly Tool Amend = new(BuiltinToolNames.AmendPlan, "Replace unfinished steps only. During review add missing work.", Schema);

    internal static ImmutableArray<Tool> Visible(TaskPlan plan, ImmutableArray<Tool> tools, PlanningMode mode)
    {
        bool automatic = mode.TracksOperations();

        var amend = Amend;

        var create = Create;

        if (automatic)
        {
            amend = new(BuiltinToolNames.AmendPlan, "Replace only remaining operations. " + Operations, Schema);

            create = CreateOperations(tools);
        }

        if (plan.Reviewing)
        {
            ImmutableArray<Tool> review = [Block];

            if (!plan.Recovered)
            {
                review = [amend, Block];
            }

            if (automatic)
            {
                review = review.AddRange(tools.Where(tool => tool.Effect == ToolEffect.Inspect));
            }

            return review;
        }

        if (plan.Items.Length == 0)
        {
            ImmutableArray<Tool> initial = [create, Block, .. tools.Where(t => t.Effect == ToolEffect.Inspect)];

            return initial;
        }

        if (!automatic)
        {
            tools = tools.Add(Complete);
        }

        ImmutableArray<Tool> working = [.. tools, amend, Block];

        return working;
    }

    internal static bool IsBlock(string name)
    {
        bool block = name == BuiltinToolNames.BlockPlan;

        return block;
    }
}
