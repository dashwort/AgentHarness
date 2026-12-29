using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Ports.Outbound;

/// <summary>Provides streamed model responses.</summary>
public interface IModelProvider
{
    /// <summary>The identity used to detect model configuration changes.</summary>
    string Identity => GetType().FullName + ":" + Capabilities.Model;

    /// <summary>The model features and limits.</summary>
    Capabilities Capabilities
    {
        get;
    }

    /// <summary>Streams response fragments from the model.</summary>
    IAsyncEnumerable<Delta> StreamAsync(ModelInput input, CancellationToken token);
}
