using AgentHarness.Domain;

namespace AgentHarness.Ports.Inbound;

/// <summary>Applies an operator decision under the session lease.</summary>
public interface IRecoverSession
{
    /// <summary>Records a decision and continues the session when eligible.</summary>
    Task<State> RecoverAsync(string id, RecoveryDecision decision, CancellationToken token = default);
}
