namespace AgentHarness.Domain;

/// <summary>A tool description and its input schema.</summary>
public record Tool(string Name, string Description, string Schema = """{"type":"object","properties":{}}""",
    bool Initial = false, ToolEffect Effect = ToolEffect.Unknown)
{
    /// <summary>Host policy used for execution, independent of the model-facing schema.</summary>
    public ToolRegistration Registration { get; init; } = new();
}
