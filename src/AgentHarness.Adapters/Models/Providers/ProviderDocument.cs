using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentHarness.Adapters.Models.Providers;

/// <summary>Studio defaults shared with the command line.</summary>
public sealed record ProviderDocument
{
    /// <summary>Gets the profile name for new chats.</summary>
    public string DefaultProvider
    {
        get; init;
    } = "Ollama";

    /// <summary>Gets the configured servers.</summary>
    public ProviderProfile[] Providers
    {
        get; init;
    } = [new()];

    /// <summary>Gets unrelated settings retained on save.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra
    {
        get; init;
    }

    /// <summary>Gets the default connection.</summary>
    [JsonIgnore]
    public ProviderProfile Default => Providers.Single(p => p.Name == DefaultProvider);

    /// <summary>Prevents an add or rename from overwriting a different connection.</summary>
    public void ValidateName(string name, string? editing)
    {
        bool taken = Providers.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrWhiteSpace(name) || name == "+ Add provider")
        {
            throw new ArgumentException("Enter a connection name.");
        }

        if (taken && name != editing)
        {
            throw new ArgumentException("That connection name is already in use. Choose another name.");
        }
    }

    /// <summary>Resolves an explicit provider and endpoint before consulting the Studio default.</summary>
    public ProviderProfile Resolve(string? provider, string? endpoint)
    {
        string type = provider ?? Default.Provider;

        var template = ProviderCatalog.Presets.SingleOrDefault(p => p.Provider == type)
            ?? throw new ArgumentException("Unknown provider. Choose a provider from the catalog.");

        var matches = Providers.Where(p => p.Provider == type);

        if (endpoint != null)
        {
            string target = endpoint.TrimEnd('/');

            matches = matches.Where(p => p.Endpoint.TrimEnd('/') == target);

            if (target != template.Endpoint)
            {
                template = new ProviderProfile(template.Name, type, target);
            }
        }

        var saved = matches.FirstOrDefault(p => p.Name == DefaultProvider);

        var available = matches.ToArray();

        if (saved == null && available.Length > 1)
        {
            throw new ArgumentException("Multiple matching connections. Choose a unique --endpoint or set the default in Studio.");
        }

        var result = saved ?? available.FirstOrDefault() ?? template;

        result.Address();

        return result;
    }

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Providers);

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in Providers)
        {
            ArgumentNullException.ThrowIfNull(item);

            if (string.IsNullOrWhiteSpace(item.Name) || !names.Add(item.Name))
            {
                throw new ArgumentException("Give every provider a unique name.");
            }

            if (!ProviderCatalog.Presets.Any(p => p.Provider == item.Provider))
            {
                throw new ArgumentException("Unknown provider in " + item.Name + ".");
            }

            ArgumentNullException.ThrowIfNull(item.Endpoint);

            ArgumentNullException.ThrowIfNull(item.Model);

            bool badWindow = item.Window is < 1024 or > 2000000;

            if (badWindow || item.TokenBudget > 40000000 || item.TokenBudget < item.Window)
            {
                throw new ArgumentException("Check the context window and token budget in " + item.Name + ".");
            }

            bool invalidCommand = item.CommandMinutes is < 1 or > 1440;

            if (invalidCommand || item.RunMinutes is < 1 or > 1440)
            {
                throw new ArgumentException("Check time limits in " + item.Name + ".");
            }

            item.CheckBinding();
        }

        if (!Providers.Any(p => p.Name == DefaultProvider))
        {
            throw new ArgumentException("defaultProvider must name an existing connection.");
        }
    }
}
