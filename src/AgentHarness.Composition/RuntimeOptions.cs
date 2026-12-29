using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Composition;

/// <summary>Host configuration for a single workspace and private session store.</summary>
public sealed record RuntimeOptions(string Workspace, string Home, Permissions Permissions, Limits Limits,
    IReadOnlyList<string> SkillRoots)
{
    /// <summary>Gets the optional shell lookup path for an isolated host.</summary>
    public string? ExecutablePath
    {
        get; init;
    }

    /// <summary>Gets additional tools supplied by the host.</summary>
    public IEnumerable<HostTool> AdditionalTools
    {
        get; init;
    } = [];

    /// <summary>Gets a host decorator for the tool ports.</summary>
    public Func<IToolSet, IPermissionPolicy, IToolSet>? Decorate
    {
        get; init;
    }

    /// <summary>Requests a fresh decision from the host for an individual action.</summary>
    public Func<Call, CancellationToken, ValueTask<bool>>? Confirm
    {
        get; init;
    }

    /// <summary>Gets the optional local tool server.</summary>
    public string? McpProgram
    {
        get; init;
    }

    /// <summary>Gets the host selection of tools.</summary>
    public IReadOnlyList<string>? EnabledTools
    {
        get; init;
    }

    /// <summary>Gets the timeout for an individual command.</summary>
    public int CommandSeconds { get; init; } = 30;

    /// <summary>Receives transient command output.</summary>
    public Action<string>? CommandProgress
    {
        get; init;
    }
}
