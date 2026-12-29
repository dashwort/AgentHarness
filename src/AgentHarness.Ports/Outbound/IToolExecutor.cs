using AgentHarness.Domain;

namespace AgentHarness.Ports.Outbound;

/// <summary>Executes a tool call.</summary>
public interface IToolExecutor
{
    /// <summary>Returns a known result or an uncertain output. Thrown failures leave the call pending for recovery.</summary>
    ValueTask<Output> ExecuteAsync(Call call, CancellationToken token);
}
