namespace AgentHarness.Core.Ports.Outbound;

/// <summary>Identifies the permission policy enforced by an executor.</summary>
public interface IPolicyBound
{
    /// <summary>The permission policy enforced by this executor.</summary>
    IPermissionPolicy Guard
    {
        get;
    }
}
