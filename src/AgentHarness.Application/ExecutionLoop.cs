using System.Collections.Immutable;
using AgentHarness.Domain;
using AgentHarness.Ports.Inbound;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

internal sealed class ExecutionLoop(SessionCheckpoint session, SessionEvents events, IContextManager context,
    IToolRegistry registry, ModelInteraction interaction, PlanCoordinator plans, ActionDispatcher actions)
{
    public async Task<State> RunAsync(CancellationToken caller)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(caller);

        deadline.CancelAfter(TimeSpan.FromSeconds(session.Limits.Seconds));

        session.Token = deadline.Token;

        await session.SaveAsync(session.Token);

        await events.Emit("started");

        if (session.Current.Plan is TaskPlan plan)
        {
            await events.Observe(new(session.Current.Request.Id, "plan")
            {
                Plan = plan
            });
        }

        try
        {
            while (true)
            {
                session.Token.ThrowIfCancellationRequested();

                var stop = await RunTurn();

                if (stop != null)
                {
                    var finished = await Finish(stop.Value);

                    return finished;
                }
            }
        }
        catch (OperationCanceledException)
        {
            var reason = caller.IsCancellationRequested ? Reason.Cancelled : Reason.TimeLimit;

            var finished = await Finish(reason);

            return finished;
        }
    }

    private async Task<Context> BuildContext(ImmutableArray<Tool> visible, int budget)
    {
        var frame = context.Build(session.Current, visible, budget);

        await ObserveContext(frame, budget);

        return frame;
    }

    private async ValueTask ObserveContext(Context frame, int budget)
    {
        await events.Observe(new(session.Current.Request.Id, "context")
        {
            Context = new(frame.Tokens, budget, frame.Input.MaxOutput, frame.Compacted)
        });
    }

    private async Task<State> Finish(Reason reason)
    {
        session.Current = session.Current with
        {
            Stop = reason,
            DroppedEvents = events.Dropped,
            Outcome = CompletionEvaluator.Evaluate(session.Current, reason)
        };

        await session.SaveAsync(CancellationToken.None);

        await events.Emit("finished", reason.ToString());

        if (events.Dropped != session.Current.DroppedEvents)
        {
            session.Current = session.Current with
            {
                DroppedEvents = events.Dropped
            };

            await session.SaveAsync(CancellationToken.None);
        }

        return session.Current;
    }

    private async Task<Reason?> RunTurn()
    {
        var metrics = session.Current.Metrics;

        if (metrics.Turns >= session.Limits.Turns)
        {
            return Reason.TurnLimit;
        }

        if (IsCostLimitReached(metrics))
        {
            return Reason.CostLimit;
        }

        var visible = VisibleTools();

        var budget = Math.Min(interaction.Capabilities.Window, session.Limits.Context);

        var frame = await BuildContext(visible, budget);

        if (frame.Tokens >= budget)
        {
            return Reason.ContextLimit;
        }

        var remaining = session.Limits.Tokens - metrics.InputTokens - metrics.OutputTokens - frame.Tokens;

        if (remaining <= 0)
        {
            return Reason.TokenLimit;
        }

        var input = frame.Input with
        {
            MaxOutput = Math.Min(remaining, frame.Input.MaxOutput)
        };

        metrics = metrics with
        {
            PeakContext = Math.Max(metrics.PeakContext, frame.Tokens),
            Compactions = metrics.Compactions + (frame.Compacted ? 1 : 0),
            Turns = metrics.Turns + 1
        };

        var response = await interaction.ReadModel(input, metrics, frame.Tokens);

        if (session.Current.Metrics.InputTokens + session.Current.Metrics.OutputTokens > session.Limits.Tokens)
        {
            return Reason.TokenLimit;
        }

        if (session.Current.Metrics.Cost > session.Limits.Cost)
        {
            return Reason.CostLimit;
        }

        if (response.Failure is Reason failure)
        {
            return failure;
        }

        var reason = await HandleResponse(response, visible, budget);

        return reason;
    }

    private ImmutableArray<Tool> VisibleTools()
    {
        session.RequestedCursor = session.Current.Plan?.Cursor ?? 0;

        var visible = registry.Tools.Where(t => t.Initial || session.Current.Discovered.Contains(t.Name)).ToImmutableArray();

        if (session.Current.Plan != null)
        {
            visible = PlanTool.Visible(session.Current.Plan, visible);
        }

        return visible;
    }

    private bool IsCostLimitReached(Metrics metrics)
    {
        if (session.Limits.Cost == null)
        {
            return false;
        }

        var reached = metrics.Cost >= session.Limits.Cost || interaction.Capabilities.InputPerMillion == null || interaction.Capabilities.OutputPerMillion == null;

        return reached;
    }

    private async Task<Reason?> HandleResponse(ModelResponse response, ImmutableArray<Tool> visible, int budget)
    {
        if (response.Calls.Length == 0)
        {
            string answer = response.Text;

            if (session.Current.Plan is TaskPlan plan)
            {
                var decision = await plans.ReviewAnswer(plan, answer);

                return decision;
            }

            var completed = plans.CompleteAnswer(answer);

            return completed;
        }

        var reason = await actions.RunCalls(response.Calls, visible, budget);

        return reason;
    }
}
