using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Inbound;
using AgentHarness.Core.Ports.Outbound;
using System.Security.Cryptography;
using System.Text;

namespace AgentHarness.Core.Application;

/// <summary>Runs and resumes agent sessions.</summary>
public sealed class AgentRunner(IModelProvider model, IToolRegistry registry, IToolExecutor executor,
    IPermissionPolicy policy, ISessionStore store, IContextManager context, IExecutionObserver? observer = null,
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

        if (request.RequirePlan)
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

        if (state.Pending != null)
        {
            var ambiguous = state with
            {
                Stop = Reason.AmbiguousAction
            };

            return ambiguous;
        }

        if (state.Plan?.Blocker != null || state.Stop == Reason.PlanBlocked)
        {
            var blocked = state with
            {
                Stop = Reason.PlanBlocked
            };

            return blocked;
        }

        if (state.Stop == Reason.Completed)
        {
            extensions?.Discard();

            return state;
        }

        if (ConfigurationChanged(state))
        {
            var changed = state with
            {
                Stop = Reason.ConfigurationChanged
            };

            return changed;
        }

        extensions?.Open(true);

        var result = await Loop(state with
        {
            Stop = null
        }, token);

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
            .Select(t => new { t.Name, t.Schema, t.Initial });

        var bytes = Encoding.UTF8.GetBytes(Wire.Encode(definitions));

        string digest = Convert.ToHexStringLower(SHA256.HashData(bytes));

        string configuration = policy.Summary + "\nExecutor=" + executor.GetType().FullName + "\nTools=" + digest;

        return configuration;
    }

    private async Task<State> Loop(State state, CancellationToken caller)
    {
        var session = new RunnerSession(model, registry, executor, policy, store, context, observer, state);

        var result = await session.RunAsync(caller);

        if (result.Stop == Reason.Completed)
        {
            extensions?.Discard();
        }

        return result;
    }
}
