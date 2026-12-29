using System.Collections.Immutable;
using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Ports.Inbound;

/// <summary>Builds model context for an agent session.</summary>
public interface IContextManager
{
    /// <summary>Builds the model input within a token budget.</summary>
    Context Build(State state, ImmutableArray<Tool> available, int budget);
}
