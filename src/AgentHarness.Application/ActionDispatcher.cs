using AgentHarness.Ports.Outbound;
using System.Collections.Immutable;
using System.Diagnostics;
using AgentHarness.Domain;

namespace AgentHarness.Application;

internal sealed class ActionDispatcher(SessionCheckpoint session, SessionEvents events, PlanCoordinator plans,
    ToolInvocation invocation, ToolHistory history, LoopDetector detector, IModelProtocol protocol)
{
    private readonly HashSet<string> _blocked = [];

    internal async Task<Reason?> RunCalls(Call[] calls, ImmutableArray<Tool> visible, int budget)
    {
        bool single = calls.Length > 1 && !ToolResources.Independent(protocol, calls, visible);

        Call[] executable = calls;

        if (single)
        {
            executable = [calls[0]];
        }

        if (detector.IsInspection(calls[0].Name) && detector.RepeatedReads(executable))
        {
            return Reason.RepeatedAction;
        }

        if (single)
        {
            var reason = await RunFirst(calls[0], visible, budget);

            return reason;
        }

        foreach (var action in calls)
        {
            int errors = session.Current.Metrics.ToolErrors;

            var reason = await RunAction(action, visible, budget);

            if (reason != null)
            {
                return reason;
            }

            if (session.Current.Metrics.ToolErrors > errors)
            {
                break;
            }
        }

        return null;
    }

    private async Task<Reason?> RunFirst(Call call, ImmutableArray<Tool> visible, int budget)
    {
        var reason = await RunAction(call, visible, budget);

        if (reason != null)
        {
            return reason;
        }

        session.Apply(Reminders.Request(RuntimeReminder.Separate));

        return null;
    }

    private async Task<Reason?> RunAction(Call call, ImmutableArray<Tool> visible, int budget)
    {
        var metrics = session.Current.Metrics;

        if (metrics.Actions >= session.Limits.Actions)
        {
            return Reason.ActionLimit;
        }

        var action = protocol.ActionKey(call);

        var repeated = RepeatPolicy.Count(session.Current, action);

        if (session.Current.Plan is { Reviewing: true, Recovered: true } && !PlanTool.IsBlock(call.Name))
        {
            var blocked = await plans.BlockPlan("Review still requires work after recovery: " + call.Name);

            return blocked;
        }

        if (_blocked.Contains(action) || detector.IsRepeatedCycle(call, action, repeated))
        {
            return Reason.RepeatedAction;
        }

        session.Apply(new ActionBegan(call, history.Intent(call), action, repeated));

        await session.SaveAsync(session.Token);

        await events.ToolEvent("tool", call);

        var output = await ExecuteAndRecord(call, visible, budget, action);

        var reason = ReviewResult(output);

        return reason;
    }

    private Reason? ReviewResult(Output output)
    {
        if (output.Uncertain)
        {
            return Reason.AmbiguousAction;
        }

        if (session.Current.Plan?.Blocker != null)
        {
            return Reason.PlanBlocked;
        }

        if (output.ApprovalRefused)
        {
            return Reason.ActionDenied;
        }

        return null;
    }

    private async Task<Output> ExecuteAndRecord(Call call, ImmutableArray<Tool> visible, int budget, string action)
    {
        var previous = session.Current.Plan;

        var toolStart = Stopwatch.GetTimestamp();

        var output = await invocation.ExecuteTool(call, visible);

        if (output.Uncertain)
        {
            session.Apply(new EffectUncertain(output.Text));

            await session.SaveAsync(CancellationToken.None);

            await events.ToolEvent("tool_error", call, output);

            return output;
        }

        if (output.Denied)
        {
            _blocked.Add(action);
        }

        long elapsed = Stopwatch.GetElapsedTime(toolStart).Ticks;

        session.Apply(history.Observe(call, protocol.Encode(call), output, elapsed, budget));

        var stop = ReviewResult(output);

        if (stop != null)
        {
            session.Apply(new RunFinished(stop.Value, events.Dropped));
        }

        await session.SaveAsync(CancellationToken.None);

        if (previous != session.Current.Plan)
        {
            await plans.NotifyPlan();
        }

        await events.ToolEvent(output.Failed ? "tool_error" : "tool_result", call, output);

        return output;
    }
}
