namespace AgentHarness.Core.Domain;

/// <summary>The resource limits for an agent session.</summary>
public record Limits(int Turns = 20, int Actions = 32, int Tokens = 60_000,
    decimal? Cost = null, int Seconds = 300, int Retries = 2, int Repeats = 2, int Context = 8192,
    int Output = 2048, int ToolChars = 1800, int CompactAt = 85, int CompactTo = 65)
{
    /// <summary>Reserves space for a continuation marker within the runner's tool output cap.</summary>
    public int ReadPageSize()
    {
        int size = Math.Min(ToolChars, Math.Max(2, Context / 2 - 100));

        return size;
    }
}
