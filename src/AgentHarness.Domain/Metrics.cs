namespace AgentHarness.Domain;

/// <summary>Resource usage and execution counters.</summary>
public record Metrics(int Turns = 0, int Actions = 0, int InputTokens = 0, int OutputTokens = 0,
    decimal? Cost = null, int ModelCalls = 0, int ModelErrors = 0, int ToolErrors = 0,
    int Denials = 0, int PeakContext = 0, int Compactions = 0, int Retries = 0, long ExternalTicks = 0)
{
    /// <summary>Gets the number of attempts with estimated input or output usage.</summary>
    public int EstimatedAttempts
    {
        get; init;
    }

    /// <summary>Gets interrupted or in-flight attempts with incomplete usage reporting.</summary>
    public int UncertainAttempts
    {
        get; init;
    }
}
