using System.Net.Http.Json;
using System.Text.Json;

namespace AgentHarness.Adapters.Models.Providers;

/// <summary>Installs a user-approved tag on local Ollama.</summary>
public static class OllamaDownload
{
    /// <summary>Streams progress until Ollama confirms the installation.</summary>
    public static async Task PullAsync(HttpClient client, ProviderProfile profile, string tag, IProgress<string>? progress, CancellationToken token)
    {
        var address = profile.Address();

        if (!address.IsLoopback || profile.Provider != "ollama" || string.IsNullOrWhiteSpace(tag))
        {
            throw new ArgumentException("Enter a model tag for a local Ollama connection.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, "api/pull"));

        request.Content = JsonContent.Create(new
        {
            model = tag,
            stream = true
        });

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);

        response.EnsureSuccessStatusCode();

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));

        while (await reader.ReadLineAsync(token) is string line)
        {
            using var body = JsonDocument.Parse(line);

            var status = Describe(body.RootElement);

            progress?.Report(status);

            if (status == "success")
            {
                return;
            }
        }

        throw new IOException("Download interrupted. Retry to resume.");
    }

    private static string Describe(JsonElement data)
    {
        if (data.TryGetProperty("error", out _))
        {
            throw new InvalidDataException("Download failed. Check the model tag and available disk space.");
        }

        var status = data.GetProperty("status").GetString()!;

        if (data.TryGetProperty("total", out var total) && data.TryGetProperty("completed", out var done))
        {
            double percent = done.GetDouble() / Math.Max(1, total.GetDouble());

            status += $" {percent:P0}";
        }

        return status;
    }
}
