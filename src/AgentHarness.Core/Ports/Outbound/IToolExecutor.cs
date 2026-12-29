using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Ports.Outbound;

/// <summary>Executes a tool call.</summary>
public interface IToolExecutor
{
    /// <summary>Executes the supplied request.</summary>
    ValueTask<Output> ExecuteAsync(Call call, CancellationToken token);
}
