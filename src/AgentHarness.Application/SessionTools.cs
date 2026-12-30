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
            visible = PlanTool.Visible(state.Plan, visible);
        }

        return visible;
    }
}
