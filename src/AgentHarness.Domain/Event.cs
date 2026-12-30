namespace AgentHarness.Domain;

/// <summary>An execution event for a session.</summary>
public record Event(string Session, string Kind, string Detail = "")
{
    /// <summary>Gets the latest task plan when it changes.</summary>
    public TaskPlan? Plan
    {
        get; init;
    }

    /// <summary>Gets the bounded tool description intended for the chat timeline.</summary>
    public string? Display
    {
        get; init;
    }

    /// <summary>Gets context information when the event describes a model frame.</summary>
    public ContextUsage? Context
    {
        get;
        init;
    }

    /// <summary>Gets cumulative runtime metrics when available.</summary>
    public Metrics? Metrics
    {
        get;
        init;
    }

    /// <summary>Gets the provider reported input count, when supplied.</summary>
    public int? ReportedInput
    {
        get;
        init;
    }

    /// <summary>Gets the provider reported output count, when supplied.</summary>
    public int? ReportedOutput
    {
        get;
        init;
    }

    /// <summary>Gets the maximum output tokens admitted for the settled attempt.</summary>
    public int? AdmittedOutput
    {
        get; init;
    }

    /// <summary>Gets the finish reason reported by the provider, if available.</summary>
    public ModelFinish? ModelFinish
    {
        get; init;
    }

    /// <summary>Gets the event creation time.</summary>
    public DateTimeOffset At
    {
        get;
        init;
    } = DateTimeOffset.UtcNow;

    /// <summary>Stable ID for correlating tool events with evidence.</summary>
    public string? OperationId
    {
        get; init;
    }
}
