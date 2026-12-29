namespace AgentHarness.Ports.Outbound;

/// <summary>Executes only enabled tools and enforces their permissions at the point of use.</summary>
public interface IToolSet : IToolRegistry, IToolExecutor
{
    /// <summary>Identifies the permissions used to run and resume this session.</summary>
    string Summary
    {
        get;
    }
}
