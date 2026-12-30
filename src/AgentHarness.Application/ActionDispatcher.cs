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

        string[]? keys = null;

        if (detector.IsInspection(executable[0].Name))
        {
            keys = executable.Select(protocol.ActionKey).ToArray();

            if (detector.RepeatedReads(keys))
            {
                return Reason.RepeatedAction;
            }
        }

        for (int index = 0; index < executable.Length; index++)
        {
            int errors = session.Current.Metrics.ToolErrors;

            var reason = await RunAction(executable[index], visible, budget, keys?[index]);

            if (reason != null)
            {
                return reason;
            }

            if (single)
            {
                session.Apply(Reminders.Request(RuntimeReminder.Separate));
            }

            if (session.Current.Metrics.ToolErrors > errors)
            {
                break;
            }
        }

        return null;
    }

    private async Task<Reason?> RunAction(Call call, ImmutableArray<Tool> visible, int budget, string? key)
    {
        var metrics = session.Current.Metrics;

        if (metrics.Actions >= session.Limits.Actions)
        {
            return Reason.ActionLimit;
        }

        var action = key ?? protocol.ActionKey(call);

        var repeated = RepeatPolicy.Count(session.Current, action);

        var tool = visible.FirstOrDefault(candidate => candidate.Name == call.Name);

        bool exhausted = session.Current.Plan is { Reviewing: true, Recovered: true };

        if (exhausted && !PlanTool.IsBlock(call.Name) &&
            !SessionTools.AllowedInReview(session.Current, tool, protocol, call))
        {
            var blocked = await plans.BlockPlan("Review still requires work after recovery: " + call.Name);

            return blocked;
        }

        if (_blocked.Contains(action) || detector.IsRepeatedCycle(call, action, repeated))
        {
            return Reason.RepeatedAction;
        }

        var intent = await session.Workspace.PrepareAsync(session.Current, history.Intent(call, tool), session.Token);

        if (intent == null)
        {
            return Reason.WorkspaceBusy;
        }

        session.Apply(new ActionBegan(call, intent, action, repeated));

        await session.SaveAsync(session.Token);

        await events.ToolEvent("tool", call);

        var reason = await ExecuteAndRecord(call, visible, budget, action);

        return reason;
    }

    private Reason? ReviewResult(Output output)
    {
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

    private async Task<Reason?> ExecuteAndRecord(Call call, ImmutableArray<Tool> visible, int budget, string action)
    {
        var previous = session.Current.Plan;

        var toolStart = Stopwatch.GetTimestamp();

        var output = await invocation.ExecuteTool(call, visible);

        if (output.Uncertain)
        {
            session.Apply(new EffectUncertain(output.Text));

            await session.SaveAsync(CancellationToken.None);

            await events.ToolEvent("tool_error", call, output);

            return Reason.AmbiguousAction;
        }

        if (output.Denied)
        {
            _blocked.Add(action);
        }

        long elapsed = Stopwatch.GetElapsedTime(toolStart).Ticks;

        var fact = history.Observe(call, protocol.Encode(call), output, elapsed, budget);

        session.Apply(await session.Workspace.ObserveAsync(session.Current, fact, session.Token));

        var advanced = OperationPlan.Advance(session.Current);

        if (advanced != null)
        {
            session.Apply(new PlanChanged(advanced));
        }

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

        return stop;
    }
}
