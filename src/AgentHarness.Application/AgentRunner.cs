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
    /// <summary>Starts a new session.</summary>
    public async Task<State> RunAsync(Request request, CancellationToken token = default)
    {
        await using var lease = await store.LeaseAsync(request.Id, token);

        var saved = await store.LoadAsync(request.Id, token);

        if (saved?.Stop == Reason.Completed)
        {
            extensions?.Discard();
        }

        if (saved != null)
        {
            throw new InvalidOperationException("Session already exists. Use resume.");
        }

        extensions?.Open(false);

        var state = new State(request, Configuration(), model.Identity, [], [], new());

        if (request.Planning != PlanningMode.None)
        {
            state = state with
            {
                Plan = TaskPlans.Create()
            };
        }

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

        var tool = registry.Tools.SingleOrDefault(candidate => candidate.Name == state.Pending?.Name);

        var restored = SessionRecovery.Apply(state, decision, tool?.Effect ?? ToolEffect.Unknown, DateTimeOffset.UtcNow);

        await store.SaveAsync(restored, token);

        var result = await Continue(restored, token);

        return result;
    }

    private async Task<State> Continue(State state, CancellationToken token)
    {
        if (state.Pending != null)
        {
            var ambiguous = state with
            {
                Stop = Reason.AmbiguousAction,
                Outcome = TaskOutcome.Blocked
            };

            return ambiguous;
        }

        if (state.Stop != Reason.Abandoned && HasBlocker(state))
        {
            var blocked = state with
            {
                Stop = Reason.PlanBlocked,
                Outcome = TaskOutcome.Blocked
            };

            return blocked;
        }

        if (state.Stop is Reason.Completed or Reason.Abandoned or Reason.ActionDenied)
        {
            var terminal = FinishStopped(state);

            return terminal;
        }

        if (ConfigurationChanged(state))
        {
            var changed = state with
            {
                Stop = Reason.ConfigurationChanged,
                Outcome = TaskOutcome.Blocked
            };

            return changed;
        }

        extensions?.Open(true);

        var result = await Loop(state with
        {
            Outcome = null,
            Stop = null
        }, token);

        return result;
    }

    private static bool HasBlocker(State state)
    {
        bool blocked = state.Plan?.Blocker != null || state.Stop == Reason.PlanBlocked;

        return blocked;
    }

    private State FinishStopped(State state)
    {
        if (state.Stop != Reason.ActionDenied)
        {
            extensions?.Discard();
        }

        return state;
    }

    private bool ConfigurationChanged(State state)
    {
        var changed = state.Model != model.Identity || state.Permissions != Configuration();

        return changed;
    }

    private string Configuration()
    {
        var definitions = registry.Tools.OrderBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => new { t.Name, t.Schema, t.Initial, t.Effect });

        var bytes = Encoding.UTF8.GetBytes(protocol.Encode(definitions));

        string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));

        string configuration = registry.Summary + "\nTools=" + digest;

        return configuration;
    }

    private async Task<State> Loop(State state, CancellationToken caller)
    {
        var session = new SessionCheckpoint(state, store);

        var events = new SessionEvents(session, observer, protocol);

        var plans = new PlanCoordinator(session, events, protocol);

        var invocation = new ToolInvocation(session, registry, context, plans, protocol);

        var history = new ToolHistory(session, registry, protocol);

        var actions = new ActionDispatcher(session, events, plans, invocation, history, new LoopDetector(session, protocol), protocol);

        var interaction = new ModelInteraction(session, model, events, protocol);

        var loop = new ExecutionLoop(session, events, context, registry, interaction, plans, actions);

        var result = await loop.RunAsync(caller);

        if (result.Stop == Reason.Completed)
        {
            extensions?.Discard();
        }

        return result;
    }
}
