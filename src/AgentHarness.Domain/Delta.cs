namespace AgentHarness.Domain;

/// <summary>A streamed model response fragment.</summary>
public record Delta(string Text = "", Call? Call = null, int? InputTokens = null, int? OutputTokens = null, string? ReasoningSummary = null)
{
    /// <summary>Gets the provider termination reason when available.</summary>
    public ModelFinish? Finish
    {
        get; init;
    }

    /// <summary>Marks an explicit switch from native calls to the text tool protocol.</summary>
    public bool TextTools
    {
        get; init;
    }
}
