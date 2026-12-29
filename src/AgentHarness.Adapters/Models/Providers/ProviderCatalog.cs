namespace AgentHarness.Adapters.Models.Providers;

/// <summary>Connection presets. Model names are supplied by each server.</summary>
public static class ProviderCatalog
{
    /// <summary>Gets the built-in connection templates.</summary>
    public static IReadOnlyList<ProviderProfile> Presets
    {
        get;
    } =
    [
        new(),
        Hosted("OpenAI", "openai", "https://api.openai.com/v1", "OPENAI_API_KEY"),
        Hosted("Anthropic", "anthropic", "https://api.anthropic.com/v1", "ANTHROPIC_API_KEY"),
        Hosted("Google Gemini", "gemini", "https://generativelanguage.googleapis.com/v1beta/openai", "GEMINI_API_KEY"),
        Hosted("OpenRouter", "openrouter", "https://openrouter.ai/api/v1", "OPENROUTER_API_KEY"),
        Hosted("Groq", "groq", "https://api.groq.com/openai/v1", "GROQ_API_KEY"),
        Hosted("Mistral", "mistral", "https://api.mistral.ai/v1", "MISTRAL_API_KEY"),
        Hosted("DeepSeek", "deepseek", "https://api.deepseek.com/v1", "DEEPSEEK_API_KEY"),
        Hosted("xAI", "xai", "https://api.x.ai/v1", "XAI_API_KEY"),
        new("OpenAI compatible", "compatible", "http://localhost:1234/v1")
    ];

    private static ProviderProfile Hosted(string name, string provider, string endpoint, string key)
    {
        var profile = new ProviderProfile(name, provider, endpoint, EnvironmentKey: key, KeyEndpoint: endpoint);

        return profile;
    }
}
