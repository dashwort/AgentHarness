namespace AgentHarness.Adapters.Models.Providers;

/// <summary>A named server with a preferred model and a reference to its credentials.</summary>
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record ProviderProfile(string Name = "Ollama", string Provider = "ollama",
    string Endpoint = "http://localhost:11434", string Model = "", string? EnvironmentKey = null,
    string? Credential = null, string? KeyEndpoint = null)
{
    /// <summary>Maximum minutes for one attached shell command.</summary>
    public int CommandMinutes { get; init; } = 20;

    /// <summary>Maximum minutes for one Studio run.</summary>
    public int RunMinutes { get; init; } = 60;

    /// <summary>Gets the preferred context window for new conversations.</summary>
    public int Window
    {
        get; init;
    } = 32768;

    /// <summary>Gets the cumulative budget for new conversations.</summary>
    public int TokenBudget
    {
        get; init;
    } = 250000;

    /// <summary>Gets whether new conversations request reasoning.</summary>
    public bool Think
    {
        get; init;
    }

    /// <summary>Chooses only a saved model or an unambiguous first choice.</summary>
    public string? SelectModel(string[] models)
    {
        if (string.IsNullOrEmpty(Model))
        {
            if (models.Length == 1)
            {
                var only = models[0];

                return only;
            }

            return null;
        }

        bool found = models.Contains(Model);

        var selected = found ? Model : null;

        return selected;
    }

    /// <summary>Checks the destination before attaching any credentials.</summary>
    public Uri Address()
    {
        var uri = new Uri(Endpoint.TrimEnd('/') + "/", UriKind.Absolute);

        bool local = uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;

        bool unsafeParts = uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0;

        bool secure = local || uri.Scheme == Uri.UriSchemeHttps;

        if (unsafeParts || !secure)
        {
            throw new ArgumentException("Use HTTPS or local HTTP without credentials, query or fragment.");
        }

        return uri;
    }

    internal void CheckBinding()
    {
        var address = Address();

        if (Credential != null || EnvironmentKey != null)
        {
            if (KeyEndpoint == null || address != new Uri(KeyEndpoint.TrimEnd('/') + "/"))
            {
                throw new ArgumentException("Check the keyEndpoint for " + Name + ".");
            }
        }
    }

    /// <summary>Resolves secrets only for the configured destination.</summary>
    public string? ReadKey()
    {
        var address = Address();

        if (Credential == null && EnvironmentKey == null)
        {
            return null;
        }

        if (KeyEndpoint == null || address != new Uri(KeyEndpoint.TrimEnd('/') + "/"))
        {
            throw new ArgumentException("The endpoint changed. Enter a key for this address.");
        }

        if (Credential != null)
        {
            var stored = ProviderCredentials.Read(Credential, address);

            return stored;
        }

        var value = Environment.GetEnvironmentVariable(EnvironmentKey!);

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("Enter an API key or set " + EnvironmentKey + ".");
        }

        return value;
    }
}
