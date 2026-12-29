using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Ports.Outbound;

/// <summary>Lists available tools.</summary>
public interface IToolRegistry
{
    /// <summary>The available tools.</summary>
    IReadOnlyList<Tool> Tools
    {
        get;
    }
}
// A bound executor enforces its own policy on every invocation, including nested calls.
