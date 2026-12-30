using System.Collections.Immutable;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

/// <summary>Applies the same tool selection to context estimates and model turns.</summary>
public static class SessionTools
{
    /// <summary>Gets the current tool catalog after discovery and planning restrictions.</summary>
    public static ImmutableArray<Tool> Visible(State state, IToolRegistry registry)
    {
        var visible = registry.Tools.Where(t => t.Initial || state.Discovered.Contains(t.Name)).ToImmutableArray();

        if (state.Plan != null)
        {
            var planned = PlanTool.Visible(state.Plan, visible, state.Request.Planning);

            if (state.Plan.Reviewing && CompletionEvaluator.Outstanding(state).Any())
            {
                planned = planned.AddRange(visible.Where(tool => tool.Registration.Purpose == ToolPurpose.Execute &&
                    tool.Effect == ToolEffect.Command));
            }

            visible = planned;
        }

        return visible;
    }

    internal static bool AllowedInReview(State state, Tool? tool, IModelProtocol protocol, Call call)
    {
        if (state.Request.Planning == PlanningMode.BeforeWork && tool?.Effect == ToolEffect.Inspect)
        {
            return true;
        }

        if (tool?.Registration.Purpose != ToolPurpose.Execute || tool.Effect != ToolEffect.Command)
        {
            return false;
        }

        var command = ToolResources.Select(protocol, call, tool);

        bool required = CompletionEvaluator.Outstanding(state).Any(check => check.Command == command);

        return required;
    }
}
