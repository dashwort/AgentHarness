using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Ports.Inbound;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Composition;

/// <summary>Entry point and read-only inspection for a configured session.</summary>
public sealed class RuntimeSession : IAsyncDisposable
{
    private readonly IAsyncDisposable _lifetime;
    private readonly IContextManager _context;
    private readonly ISessionStore _store;
    private readonly IToolSet _tools;
    private readonly Limits _limits;

    internal RuntimeSession(IAgentRunner runner, IContextManager context, ISessionStore store, IToolSet tools, IAsyncDisposable lifetime, Limits limits)
    {
        _lifetime = lifetime;

        Runner = runner;

        _context = context;

        _store = store;

        _tools = tools;

        _limits = limits;
    }

    /// <summary>Gets the session use cases.</summary>
    public IAgentRunner Runner
    {
        get;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _lifetime.DisposeAsync();
    }

    /// <summary>Reads the latest checkpoint after a stopped trial.</summary>
    public async Task<State?> InspectAsync(string id, CancellationToken token)
    {
        var state = await _store.LoadAsync(id, token);

        return state;
    }

    /// <summary>Estimates the initial context size for this configuration.</summary>
    public int InitialTokens(Request request, string model)
    {
        var limits = _limits.Tighten(request.Limits);

        var state = SessionTransitions.Start(request with
        {
            Limits = limits
        }, _tools.Summary, model, null, _limits);

        var tools = SessionTools.Visible(state, _tools);

        var context = _context.Build(state, tools, limits.Context);

        return context.Tokens;
    }
}
