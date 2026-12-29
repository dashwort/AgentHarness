namespace AgentHarness.Core.Domain;

/// <summary>The model features, pricing, and context window.</summary>
public record Capabilities(string Model = "", bool Structured = true, bool Streaming = true,
    decimal? InputPerMillion = null, decimal? OutputPerMillion = null, int Window = 32768);
