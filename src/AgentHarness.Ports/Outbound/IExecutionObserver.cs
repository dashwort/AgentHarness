using AgentHarness.Domain;

namespace AgentHarness.Ports.Outbound;

/// <summary>Receives execution events.</summary>
public interface IExecutionObserver
{
    /// <summary>Receives an execution event.</summary>
    ValueTask ObserveAsync(Event item, CancellationToken token);
}
