namespace AgentHarness.Core.Domain;

/// <summary>The result of a tool or code execution.</summary>
public record Output(string Text, bool Failed = false, string? Reference = null, bool Denied = false,
    int? ExitCode = null, string? Stdout = null, string? Stderr = null, bool TimedOut = false, bool Truncated = false);
