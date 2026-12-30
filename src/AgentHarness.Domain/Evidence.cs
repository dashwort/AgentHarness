using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>Records observed execution without trusting model assertions or result prose.</summary>
public sealed record Evidence(int Action, string Tool, ToolEffect Effect, string? Resource,
    ToolResultCode Result, int? ExitCode, string? OutputReference, DateTimeOffset ObservedAt)
{
    /// <summary>Scoped project inputs before a declared check.</summary>
    public WorkspaceSnapshot? Before
    {
        get; init;
    }

    /// <summary>Scoped project inputs after a declared check.</summary>
    public WorkspaceSnapshot? After
    {
        get; init;
    }

    /// <summary>The operation that produced this observation.</summary>
    public string? OperationId
    {
        get; init;
    }

    /// <summary>The private structured request, independent of chat rendering.</summary>
    public Call? Invocation
    {
        get; init;
    }

    /// <summary>Original provider identity for replay.</summary>
    public string? ProviderCallId
    {
        get; init;
    }

    /// <summary>Canonical comparison key, separate from the original invocation.</summary>
    public string? ActionKey
    {
        get; init;
    }

    /// <summary>Bounded raw observation for validation.</summary>
    public string ResultText
    {
        get; init;
    } = "";

    /// <summary>Catalog entries returned by this action.</summary>
    public ImmutableArray<string> Discoveries
    {
        get; init;
    } = [];

    /// <summary>Trusted registration role.</summary>
    public string Capability
    {
        get; init;
    } = "";

    /// <summary>Session revision that accepted the observation.</summary>
    public long Revision
    {
        get; init;
    }

    /// <summary>Indicates a failed exact replacement.</summary>
    public bool StaleEdit
    {
        get; init;
    }

    /// <summary>Bounded structured search hits.</summary>
    public ImmutableArray<SearchMatch> Matches
    {
        get; init;
    } = [];

    /// <summary>Whether access was denied.</summary>
    public bool Denied
    {
        get; init;
    }

    /// <summary>Display-only description for durable activity presentation.</summary>
    public string? Display
    {
        get; init;
    }
}
