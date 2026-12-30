using AgentHarness.Domain;

namespace AgentHarness.Ports.Outbound;

/// <summary>Provides streamed model responses.</summary>
public interface IModelProvider
{
    /// <summary>The identity used to detect model configuration changes.</summary>
    string Identity => Capabilities.Model;

    /// <summary>The model features and limits.</summary>
    Capabilities Capabilities
    {
        get;
    }

    /// <summary>Streams a single generation attempt. Signal TextFallback to request separate admission.</summary>
    IAsyncEnumerable<Delta> StreamAsync(ModelInput input, CancellationToken token);
}
