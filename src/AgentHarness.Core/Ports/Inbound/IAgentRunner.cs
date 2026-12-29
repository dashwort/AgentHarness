using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Ports.Inbound;

/// <summary>Runs and resumes agent sessions.</summary>
public interface IAgentRunner
{
    /// <summary>Starts a new agent session.</summary>
    Task<State> RunAsync(Request request, CancellationToken token = default);

    /// <summary>Resumes an existing agent session.</summary>
    Task<State> ResumeAsync(string id, CancellationToken token = default);
}
