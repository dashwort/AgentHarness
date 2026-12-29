namespace AgentHarness.Core.Ports.Outbound;

/// <summary>Manages private task resources while the runner holds a session lease.</summary>
public interface ISessionResources
{
    /// <summary>Initializes a fresh session or verifies a saved session.</summary>
    void Open(bool resume);

    /// <summary>Removes resources after a completed checkpoint, including interrupted cleanup.</summary>
    void Discard();
}
