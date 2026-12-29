using System.Net;

namespace AgentHarness.Adapters.Models.Providers;

/// <summary>Maps connection failures to actionable text without exposing provider responses.</summary>
public static class ProviderNotice
{
    /// <summary>Returns a safe user-facing description.</summary>
    public static string Describe(Exception error, string provider)
    {
        string message = error switch
        {
            HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => "Check your API key and access to this model.",
            HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "Request limit reached. Check quota or retry later.",
            HttpRequestException { StatusCode: null } or OperationCanceledException => "Can’t reach " + provider + ". Check the address and start the server.",
            HttpRequestException request => "Provider returned HTTP " + (int)request.StatusCode! + ". Check Settings.",
            ArgumentException or InvalidOperationException or InvalidDataException => error.Message,
            _ => "Check the API address and model list in Settings."
        };

        return message;
    }
}
