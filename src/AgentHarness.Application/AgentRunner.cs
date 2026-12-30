using AgentHarness.Domain;
using AgentHarness.Ports.Inbound;
using AgentHarness.Ports.Outbound;
using System.Security.Cryptography;
using System.Text;

namespace AgentHarness.Application;

/// <summary>Runs and resumes agent sessions.</summary>
public sealed class AgentRunner(IModelProvider model, IToolSet registry,
    ISessionStore store, IModelProtocol protocol, IContextManager context, IExecutionObserver? observer = null,
    ISessionResources? extensions = null)
    : IAgentRunner
{
    /// <summary>Gets the optional host limits and session tool budget.</summary>
    public IRunBudget? Budget
    {
        get; init;
    }

    /// <summary>Coordinates local writers and records project inputs for verification.</summary>
    public IWorkspaceGuard? Workspace
    {
        get; init;
    }

    /// <summary>Starts a new session.</summary>
    public async Task<State> RunAsync(Request request, CancellationToken token = default)
    {
        await using var lease = await store.LeaseAsync(request.Id, token);

        var saved = await store.LoadAsync(request.Id, token);

        if (saved?.IsClosed == true)
        {
            extensions?.Discard();
        }

        if (saved != null)
        {
            throw new InvalidOperationException("Session already exists. Use resume.");
        }

        if (Budget != null)
        {
            request = request with
            {
                Limits = Budget.Defaults.Tighten(request.Limits)
            };
        }

        extensions?.Open(false);

        var state = SessionTransitions.Start(request, Configuration(), model.Identity, extensions?.Snapshot, Budget?.Defaults);

        var result = await Loop(state, token);

        return result;
    }

    /// <summary>Resumes a saved session when its configuration still matches.</summary>
    public async Task<State> ResumeAsync(string id, CancellationToken token = default)
    {
        await using var lease = await store.LeaseAsync(id, token);

        var state = await store.LoadAsync(id, token) ?? throw new FileNotFoundException("Missing session.");

        var result = await Continue(state, token);

        return result;
    }

    /// <inheritdoc/>
    public async Task<State> RecoverAsync(string id, RecoveryDecision decision, CancellationToken token = default)
    {
        await using var lease = await store.LeaseAsync(id, token);

        var state = await store.LoadAsync(id, token) ?? throw new FileNotFoundException("Missing session.");

        if (ConfigurationChanged(state) && decision.Action != RecoveryAction.Abandon)
        {
            throw new InvalidOperationException("Restore the original model, workspace and permissions before recovery.");
        }

        if (SessionRecovery.WasApplied(state, decision))
        {
            return state;
        }

        var restored = SessionTransitions.Apply(state, new RecoveryRequested(decision, DateTimeOffset.UtcNow));

        if (decision.Action != RecoveryAction.Abandon)
        {
            extensions?.Restore(state.ExtensionSnapshot, decision.Action == RecoveryAction.Repair);
        }

        await store.SaveAsync(restored, token);

        if (decision.Action == RecoveryAction.Repair)
        {
            return restored;
        }

        var result = await Continue(restored, token);

        return result;
    }

    private async Task<State> Continue(State state, CancellationToken token)
    {
        var stopped = SessionTransitions.Stopped(state, ConfigurationChanged(state));

        if (stopped != null)
        {
            if (stopped.IsClosed)
            {
                extensions?.Discard();
            }

            return stopped;
        }

        extensions?.Restore(state.ExtensionSnapshot, false);

        var active = SessionTransitions.Apply(state, new RunContinued(Budget?.Defaults));

        var result = await Loop(active, token);

        return result;
    }

    private bool ConfigurationChanged(State state)
    {
        var changed = state.Model != model.Identity || state.Permissions != Configuration();

        return changed;
    }

    private string Configuration()
    {
        var definitions = registry.Tools.OrderBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => new { t.Name, t.Schema, t.Initial, t.Effect, t.Registration });

        var bytes = Encoding.UTF8.GetBytes(protocol.Encode(definitions));

        string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));

        string configuration = registry.Summary + "\nTools=" + digest;

        return configuration;
    }

    private async Task<State> Loop(State state, CancellationToken caller)
    {
        Budget?.Bind(state.Request.Limits ?? new());

        using var workspace = new WorkspaceRun(Workspace);

        var session = new SessionCheckpoint(state, store, extensions, workspace);

        var events = new SessionEvents(session, observer);

        var plans = new PlanCoordinator(session, events, protocol, registry);

        var invocation = new ToolInvocation(session, registry, context, plans, protocol);

        var history = new ToolHistory(session, registry, protocol);

        var actions = new ActionDispatcher(session, events, plans, invocation, history, new LoopDetector(session, registry), protocol);

        var interaction = new ModelInteraction(session, model, events, protocol);

        var loop = new ExecutionLoop(session, events, context, registry, interaction, plans, actions);

        var result = await loop.RunAsync(caller);

        if (result.IsClosed)
        {
            extensions?.Discard();
        }

        return result;
    }
}
