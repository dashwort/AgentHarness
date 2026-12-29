using System.Net.Http.Headers;
using System.Text.Json;

namespace AgentHarness.Adapters.Models.Providers;

/// <summary>Reads model identifiers from a single provider connection.</summary>
public static class ModelDiscovery
{
    /// <summary>Lists all available chat candidates for this account.</summary>
    public static async Task<string[]> ListAsync(HttpClient http, ProviderProfile profile, string? key, CancellationToken token)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        var pages = new HashSet<string>();

        string? path = profile.Provider == "ollama" ? "api/tags" : "models";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);

        timeout.CancelAfter(TimeSpan.FromSeconds(20));

        while (path != null)
        {
            if (!pages.Add(path) || pages.Count > 100)
            {
                throw new InvalidDataException("Model pagination did not finish.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(profile.Address(), path));

            Authorize(request, profile.Provider, key);

            using var response = await http.SendAsync(request, timeout.Token);

            Check(response);

            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));

            path = ReadPage(body.RootElement, names, profile.Provider);
        }

        string[] result = [.. names.Order(StringComparer.OrdinalIgnoreCase)];

        return result;
    }

    internal static void Authorize(HttpRequestMessage request, string provider, string? key)
    {
        if (provider == "anthropic")
        {
            request.Headers.Add("anthropic-version", "2023-06-01");

            request.Headers.Add("x-api-key", key);
        }
        else if (!string.IsNullOrWhiteSpace(key))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
    }

    private static void Check(HttpResponseMessage response)
    {
        if ((int)response.StatusCode is 401 or 403)
        {
            throw new InvalidOperationException("Access denied. Check the API key and account permissions.");
        }

        if ((int)response.StatusCode is 404 or 405)
        {
            throw new InvalidOperationException("Model listing unavailable. Check the API base address or provider.");
        }

        response.EnsureSuccessStatusCode();
    }

    private static string? ReadPage(JsonElement root, HashSet<string> names, string provider)
    {
        bool local = provider == "ollama";

        if (!root.TryGetProperty(local ? "models" : "data", out var list))
        {
            throw new InvalidDataException("The endpoint did not return a model list.");
        }

        foreach (var entry in list.EnumerateArray())
        {
            if (!entry.TryGetProperty(local ? "name" : "id", out var field))
            {
                continue;
            }

            string? id = field.GetString();

            if (IsChat(entry, id))
            {
                names.Add(id!);
            }
        }

        if (root.TryGetProperty("has_more", out var more) && more.GetBoolean())
        {
            string cursor = Uri.EscapeDataString(root.GetProperty("last_id").GetString()!);

            var prefix = provider == "anthropic" ? "models?after_id=" : "models?after=";

            string next = prefix + cursor;

            return next;
        }

        return null;
    }

    private static bool IsChat(JsonElement entry, string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        if (entry.TryGetProperty("type", out var type) && type.GetString() == "embedding")
        {
            return false;
        }

        if (entry.TryGetProperty("capabilities", out var caps) && caps.ValueKind == JsonValueKind.Array)
        {
            bool chat = caps.EnumerateArray().Any(c => c.GetString() is "completion" or "chat");

            return chat;
        }

        string[] excluded = ["embed", "bge-", "all-minilm", "whisper-", "tts-", "dall-e-", "moderation", "gpt-image-", "sora-", "transcribe"];

        bool supported = !excluded.Any(word => id.Contains(word, StringComparison.OrdinalIgnoreCase));

        return supported;
    }
}
