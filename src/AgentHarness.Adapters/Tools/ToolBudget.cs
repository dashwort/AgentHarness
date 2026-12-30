using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Adapters.Tools;

/// <summary>Shares the effective session page size across task and workspace tools.</summary>
public sealed class ToolBudget(Limits defaults) : IRunBudget
{
    /// <inheritdoc/>
    public Limits Defaults { get; } = defaults;

    internal int PageSize { get; private set; } = defaults.ReadPageSize();

    /// <inheritdoc/>
    public void Bind(Limits limits)
    {
        PageSize = limits.ReadPageSize();
    }
}
