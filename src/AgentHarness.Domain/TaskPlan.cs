namespace AgentHarness.Domain;

/// <summary>Completed items precede the cursor. The next item is active.</summary>
public sealed record TaskPlan(string[] Items, int Cursor = 0, bool Recovered = false, string? Blocker = null)
{
    /// <summary>Whether all planned work is ready for review.</summary>
    public bool Reviewing => Items.Length > 0 && Cursor == Items.Length;
}
