using AgentHarness.Adapters.Models.Providers;
using AgentHarness.Core.Domain;
using Xunit;

namespace AgentHarness.Tests.Models;

public class ProviderTests
{
    [Fact]
    public async Task SelectsOnlyInstalledOllamaModel()
    {
        var connection = new ProviderProfile();

        using var http = new HttpClient(new DiscoveryHandler("""{"models":[{"name":"installed:7b"}]}"""));

        var models = await ModelDiscovery.ListAsync(http, connection, null, default);

        Assert.Equal("installed:7b", connection.SelectModel(models));
    }

    [Fact]
    public void RequiresChoiceForMultipleOrMissingModels()
    {
        var connection = new ProviderProfile();

        Assert.Null(connection.SelectModel(["first", "second"]));

        Assert.Null(connection.SelectModel([]));

        var saved = connection with
        {
            Model = "removed"
        };

        Assert.Null(saved.SelectModel(["replacement"]));
    }

    [Fact]
    public void SettingsKeepExternalEditsAndBindCredentials()
    {
        var folder = Directory.CreateTempSubdirectory();

        var store = new ProviderSettings(folder.FullName);

        store.Load();

        var profile = new ProviderProfile(Model: "one", EnvironmentKey: "LOCAL_KEY", KeyEndpoint: "http://localhost:11434");

        store.Save(profile);

        var other = new ProviderSettings(folder.FullName);

        Assert.Equal(profile, other.Load().Default);

        File.AppendAllText(store.FilePath, " ");

        Assert.Throws<IOException>(() => store.Save(profile));

        var changed = profile with
        {
            Endpoint = "https://example.org"
        };

        Assert.Throws<ArgumentException>(() => changed.ReadKey());

        File.WriteAllText(store.FilePath, "{");

        Assert.ThrowsAny<System.Text.Json.JsonException>(() => store.Load());

        Assert.Equal(profile, store.Current.Default);

        folder.Delete(true);
    }

    [Fact]
    public async Task IgnoresEmbeddingModelsAndIncompleteEntries()
    {
        const string list = """{"models":[{"name":"nomic-embed-text:latest"},{"name":"llama:1b"},{},{"name":"other","capabilities":["embedding"]}]}""";

        using var http = new HttpClient(new DiscoveryHandler(list));

        var names = await ModelDiscovery.ListAsync(http, new(), null, default);

        Assert.Equal(["llama:1b"], names);
    }

    [Fact]
    public async Task StreamsNativeMessages()
    {
        string events = """
            data: {"type":"content_block_delta","delta":{"text":"Reply"}}

            data: {"type":"message_stop"}

            """;

        using var client = new HttpClient(new DiscoveryHandler(events));

        var model = new AnthropicModel(client, new("claude"), new Uri("https://api.anthropic.com/v1/"), "test");

        var result = new List<Delta>();

        await foreach (var delta in model.StreamAsync(new([new("user", "Question")], [], 256), default))
        {
            result.Add(delta);
        }

        Assert.Equal("Reply", Assert.Single(result).Text);
    }

    [Fact]
    public async Task RefusesDownloadsOnRemoteServers()
    {
        using var client = new HttpClient(new DiscoveryHandler("{}"));

        var server = new ProviderProfile(Endpoint: "https://example.com");

        await Assert.ThrowsAsync<ArgumentException>(() => OllamaDownload.PullAsync(client, server, "model", null, default));
    }

    [Fact]
    public void PreventsReplacingOtherNamedConnections()
    {
        var list = new ProviderDocument();

        Assert.Throws<ArgumentException>(() => list.ValidateName("Ollama", null));

        Assert.Throws<ArgumentException>(() => list.ValidateName("  ", null));

        list.ValidateName("Ollama", "Ollama");

        list.ValidateName("Office", null);
    }

    [Fact]
    public void ExplicitEndpointPicksItsOwnSavedConnection()
    {
        var main = new ProviderProfile(Model: "local");

        var second = new ProviderProfile("Office", Endpoint: "https://office.example", Model: "office");

        var document = new ProviderDocument
        {
            Providers = [main, second]
        };

        Assert.Equal(second, document.Resolve("ollama", second.Endpoint));

        Assert.Equal(main, document.Resolve(null, null));

        Assert.Empty(document.Resolve("ollama", "http://127.0.0.1:4000").Model);
    }

    [Fact]
    public async Task OpenRouterListsNestedProviderModelIds()
    {
        const string body = """{"data":[{"id":"org/custom:model"},{"id":"org/embedding"},{"id":"org/custom:model"}]}""";

        using var http = new HttpClient(new DiscoveryHandler(body));

        var server = ProviderCatalog.Presets.Single(p => p.Provider == "openrouter");

        var models = await ModelDiscovery.ListAsync(http, server, "example", default);

        Assert.Equal(["org/custom:model"], models);
    }

    [Fact]
    public async Task RejectsProviderErrorInsideSuccessResponse()
    {
        using var http = new HttpClient(new DiscoveryHandler("""{"error":"unknown model"}"""));

        await Assert.ThrowsAsync<InvalidDataException>(() => OllamaDownload.PullAsync(http, new(), "model", null, default));
    }

    [Fact]
    public void LoadsJsonWithEnvironmentReferenceAndRetainsOtherSettings()
    {
        var folder = Directory.CreateTempSubdirectory();

        try
        {
            var store = new ProviderSettings(folder.FullName);

            string data = """
                {"defaultProvider":"Office","layout":{"dark":true},"providers":[
                {"name":"Office","provider":"compatible","endpoint":"https://localhost:8443/v1","model":"custom",
                "environmentKey":"STUDIO_TEST_API_KEY","keyEndpoint":"https://localhost:8443/v1"}]}
                """;

            File.WriteAllText(store.FilePath, data);

            var saved = store.Load().Default;

            store.Save(saved);

            Assert.Equal("custom", store.Load().Default.Model);

            Assert.Contains("layout", File.ReadAllText(store.FilePath));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void VaultRoundTripNeverStoresPlaintextInJson()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var address = new Uri("https://example.org/api/");

        var secret = Guid.NewGuid().ToString("N");

        var id = ProviderCredentials.Store(address, secret);

        try
        {
            var profile = new ProviderProfile("Work", "compatible", address.AbsoluteUri,
                Credential: id, KeyEndpoint: address.AbsoluteUri);

            Assert.Equal(secret, profile.ReadKey());

            Assert.DoesNotContain(secret, System.Text.Json.JsonSerializer.Serialize(profile));

            var switched = profile with
            {
                Endpoint = "https://other.example/api",
                KeyEndpoint = "https://other.example/api"
            };

            Assert.Throws<InvalidOperationException>(() => switched.ReadKey());
        }
        finally
        {
            ProviderCredentials.Remove(id, address);
        }
    }

    [Theory]
    [InlineData("openai")]
    [InlineData("anthropic")]
    [InlineData("gemini")]
    [InlineData("openrouter")]
    [InlineData("groq")]
    [InlineData("mistral")]
    [InlineData("deepseek")]
    [InlineData("xai")]
    [InlineData("compatible")]
    public async Task ListsModelsFromEachHostedEndpoint(string kind)
    {
        var profile = ProviderCatalog.Presets.Single(p => p.Provider == kind);

        const string data = """{"data":[{"id":"test:chat"},{"id":"text-embedding-3-large"}]}""";

        var handler = new DiscoveryHandler(data);

        using var http = new HttpClient(handler);

        var models = await ModelDiscovery.ListAsync(http, profile, "fixture", default);

        Assert.Equal(["test:chat"], models);

        Assert.Equal(new Uri(profile.Address(), "models"), handler.Request!.RequestUri);

        if (kind == "anthropic")
        {
            Assert.Equal("fixture", handler.Request.Headers.GetValues("x-api-key").Single());

            Assert.True(handler.Request.Headers.Contains("anthropic-version"));

            return;
        }

        Assert.Equal("Bearer fixture", handler.Request.Headers.Authorization!.ToString());
    }

    [Fact]
    public void PreservesMultipleNamedConnectionsInOrder()
    {
        var folder = Directory.CreateTempSubdirectory();

        try
        {
            var store = new ProviderSettings(folder.FullName);

            store.Load();

            store.Save(new("Local", Endpoint: "http://localhost:16544"));

            store.Save(new(Model: "available"), false);

            var data = new ProviderSettings(folder.FullName).Load();

            Assert.Equal("Local", data.DefaultProvider);

            Assert.Equal(["Ollama", "Local"], data.Providers.Select(p => p.Name));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
