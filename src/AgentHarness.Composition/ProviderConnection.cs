using AgentHarness.Adapters.Models;
using AgentHarness.Adapters.Models.Providers;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Composition;

/// <summary>Configures the model transport using a saved provider.</summary>
public sealed class ProviderConnection
{
    private readonly ProviderProfile _profile;

    /// <summary>Resolves the selected provider and optional endpoint override.</summary>
    public ProviderConnection(string? provider, string? endpoint)
    {
        var settings = new ProviderSettings(ProviderSettings.UserFolder).Load();

        _profile = settings.Resolve(provider, endpoint);
    }

    /// <summary>Resolves an explicit endpoint, optionally matching a saved connection.</summary>
    public ProviderConnection(string home, string provider, string endpoint, string model, string? connection)
    {
        _profile = new ProviderProfile(provider, provider, endpoint, model);

        if (connection == null)
        {
            return;
        }

        var settings = new ProviderSettings(home).Load();

        _profile = settings.Providers.SingleOrDefault(p => p.Name == connection)
            ?? throw new ArgumentException("Choose a configured provider in Settings.");

        if (_profile.Provider != provider || _profile.Endpoint != endpoint)
        {
            throw new ArgumentException("The provider address changed. Select the connection again.");
        }
    }

    /// <summary>Gets the provider names supported by this installation.</summary>
    public static IEnumerable<string> Names => ProviderCatalog.Presets.Select(p => p.Provider);

    /// <summary>Gets the connection name.</summary>
    public string Name => _profile.Name;

    /// <summary>Gets the provider identifier.</summary>
    public string Provider => _profile.Provider;

    /// <summary>Gets the selected model identifier.</summary>
    public string Model => _profile.Model;

    /// <summary>Gets the configured context size.</summary>
    public int Window => _profile.Window;

    /// <summary>Gets the configured reasoning preference.</summary>
    public bool Think => _profile.Think;

    /// <summary>Gets the configured server address.</summary>
    public string Endpoint => _profile.Endpoint;

    /// <summary>Chooses the configured model when available.</summary>
    public string? SelectModel(string[] models)
    {
        var result = _profile.SelectModel(models);

        return result;
    }

    /// <summary>Reads available model names from the provider.</summary>
    public Task<string[]> ListAsync(HttpClient client, CancellationToken token)
    {
        var result = ModelDiscovery.ListAsync(client, _profile, _profile.ReadKey(), token);

        return result;
    }

    /// <summary>Gets default limits for a model.</summary>
    public static ModelProfile Defaults(string provider, string id)
    {
        var result = ModelCatalog.Resolve(provider, id);

        return result;
    }

    /// <summary>Constructs the provider for one run.</summary>
    public IModelProvider Connect(HttpClient http, Capabilities caps, bool think, string? effort = null,
        bool responses = false, Func<string, CancellationToken, ValueTask>? onThinking = null, bool useEnvironmentKey = false)
    {
        var endpoint = _profile.Address();

        var key = _profile.ReadKey();

        if (useEnvironmentKey && Provider == "openai" && endpoint.GetLeftPart(UriPartial.Authority) == "https://api.openai.com")
        {
            key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        }

        IModelProvider model = Provider switch
        {
            "anthropic" => new AnthropicModel(http, caps, endpoint, key),
            "openai" when responses => new OpenAiResponsesModel(http, caps, endpoint, key, think, effort),
            "ollama" => new HttpModel(http, caps, endpoint, true, key, think, effort)
            {
                OnThinking = onThinking
            },
            _ when Names.Contains(Provider) => new HttpModel(http, caps, endpoint, false, key, think, effort),
            _ => throw new ArgumentException("Unknown model provider.")
        };

        return model;
    }
}
