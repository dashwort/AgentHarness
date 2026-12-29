namespace AgentHarness.Domain;

/// <summary>Requires a successful observation of an exact caller-specified command.</summary>
public sealed record VerificationRequirement(string Command);
