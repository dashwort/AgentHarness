namespace AgentHarness.Core.Domain;

/// <summary>The model input and its estimated size.</summary>
public record Context(ModelInput Input, int Tokens, bool Compacted);
