namespace AgentHarness.Domain;

/// <summary>Explicit operator decision and additional cumulative budget for a stopped run.</summary>
public sealed record RecoveryDecision(RecoveryAction Action, string Explanation = "",
    int Turns = 0, int Actions = 0, int Tokens = 0, decimal Cost = 0);
