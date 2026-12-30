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
        var visible = Available(state, registry);

        if (state.Plan == null && state.Request.Planning == PlanningMode.Optional)
        {
            visible = visible.Add(PlanTool.Optional);
        }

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

    internal static ImmutableArray<Tool> Available(State state, IToolRegistry registry)
    {
        var tools = registry.Tools.Where(t => t.Initial || state.Discovered.Contains(t.Name)).ToImmutableArray();

        return tools;
    }

    internal static bool AllowedInReview(State state, Tool? tool, IModelProtocol protocol, Call call)
    {
        if (state.Request.Planning.TracksOperations() && tool?.Effect == ToolEffect.Inspect)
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
