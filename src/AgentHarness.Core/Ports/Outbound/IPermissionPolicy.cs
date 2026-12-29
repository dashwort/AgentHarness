using AgentHarness.Core.Domain;

namespace AgentHarness.Core.Ports.Outbound;

/// <summary>Decides whether a tool call is allowed.</summary>
public interface IPermissionPolicy
{
    /// <summary>A stable description of the permission policy.</summary>
    string Summary
    {
        get;
    }

    /// <summary>Checks whether a tool call is allowed.</summary>
    ValueTask<bool> AllowAsync(Call call, CancellationToken token);
}
