namespace AgentHarness.Core.Domain;

/// <summary>Indicates that a completed model response contained no answer or tool call.</summary>
public sealed class EmptyModelResponseException() : IOException("Empty model response.");
