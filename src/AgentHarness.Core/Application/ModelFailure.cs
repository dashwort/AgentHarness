using System.Net;
using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Application;

internal static class ModelFailure
{
    internal static string Describe(Exception error)
    {
        string message = error switch
        {
            EmptyModelResponseException => "The model returned no text or tool call. Retry or choose another model.",
            EndOfStreamException => "The model response ended early. Retry the request.",
            HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } =>
                "The provider denied access. Check the API key and model access in Settings.",
            HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } =>
                "The provider rate limit was reached. Check quota or retry later.",
            HttpRequestException { StatusCode: null } => "Could not reach the provider. Check the connection in Settings.",
            HttpRequestException request => "The provider returned HTTP " + (int)request.StatusCode! + ". Retry or check Settings.",
            TimeoutException => "The model request timed out. Retry the request.",
            _ => "The model request failed. Retry or check the provider in Settings."
        };

        return message;
    }
}
