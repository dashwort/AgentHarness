namespace AgentHarness.Ports.Outbound;

/// <summary>Manages private task resources while the runner holds a session lease.</summary>
public interface ISessionResources
{
    /// <summary>Initializes a fresh session or verifies a saved session.</summary>
    void Open(bool resume);

    /// <summary>Gets the most recently staged immutable snapshot.</summary>
    string? Snapshot => null;

    /// <summary>Validates or explicitly repairs private data before committing a recovery decision.</summary>
    void Restore(string? version, bool repair)
    {
        if (repair)
        {
            throw new NotSupportedException("Snapshot repair is unavailable.");
        }

        Open(true);
    }

    /// <summary>Removes resources after a completed checkpoint, including interrupted cleanup.</summary>
    void Discard();
}
