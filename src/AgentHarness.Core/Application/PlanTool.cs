using System.Collections.Immutable;
using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Application;

internal static class PlanTool
{
    private const string Schema = """{"type":"object","properties":{"steps":{"type":"array","items":{"type":"string"}}},"required":["steps"]}""";

    private static readonly Tool Create = new(BuiltinToolNames.CreatePlan, "List deliverables in order. Use a single step for one outcome. The first starts automatically.", Schema);

    private static readonly Tool Complete = new(BuiltinToolNames.CompleteStep, "Finish only the current step after doing the work. Advance automatically.");

    private static readonly Tool Amend = new(BuiltinToolNames.AmendPlan, "Replace unfinished steps only. During review add missing work.", Schema);

    internal static ImmutableArray<Tool> Visible(TaskPlan plan, ImmutableArray<Tool> tools)
    {
        if (plan.Reviewing)
        {
            ImmutableArray<Tool> review = [];

            if (!plan.Recovered)
            {
                review = [Amend];
            }

            return review;
        }

        if (plan.Items.Length == 0)
        {
            ImmutableArray<Tool> initial = [Create, .. tools.Where(t => Inspection(t.Name) && t.Name != BuiltinToolNames.SearchTools)];

            return initial;
        }

        ImmutableArray<Tool> working = [.. tools, Complete, Amend];

        return working;
    }

    internal static bool IsPlan(string name)
    {
        bool planning = name is BuiltinToolNames.CreatePlan or BuiltinToolNames.CompleteStep or BuiltinToolNames.AmendPlan;

        return planning;
    }

    internal static bool Inspection(string name)
    {
        string[] reads = [BuiltinToolNames.ReadFile, BuiltinToolNames.ListDirectory,
            BuiltinToolNames.SearchContent, BuiltinToolNames.GetOutput];

        bool read = reads.Contains(name);

        string[] discovery = [BuiltinToolNames.SearchTools, BuiltinToolNames.SearchSkills, BuiltinToolNames.LoadSkill];

        bool discover = discovery.Contains(name);

        bool taskRead = name is TaskToolNames.Read or TaskToolNames.List;

        bool result = read || discover || taskRead;

        return result;
    }
}
