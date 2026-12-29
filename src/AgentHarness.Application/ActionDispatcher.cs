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
        if (calls.Length > 1 && !IndependentReads(calls))
        {
            var reason = await RunFirst(calls[0], visible, budget);

            return reason;
        }

        if (LoopDetector.IsWorkspaceRead(calls[0].Name) && detector.RepeatedReads(calls))
        {
            return Reason.RepeatedAction;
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

        session.Current = session.Current with
        {
            Unresolved = "Only the first action was attempted. Check its result before requesting remaining actions separately."
        };

        return null;
    }

    private bool IndependentReads(Call[] calls)
    {
        bool reads = calls.All(c => c.Name == BuiltinToolNames.ReadFile && protocol.Valid(c) && protocol.Get(c, "path") != null);

        if (!reads)
        {
            return false;
        }

        bool distinct = calls.Select(c => protocol.Get(c, "path")).Distinct(StringComparer.Ordinal).Count() == calls.Length;

        return distinct;
    }

    private async Task<Reason?> RunAction(Call call, ImmutableArray<Tool> visible, int budget)
    {
        var metrics = session.Current.Metrics;

        if (metrics.Actions >= session.Limits.Actions)
        {
            return Reason.ActionLimit;
        }

        var action = protocol.Encode(call);

        var repeated = 1;

        if (session.Current.Plan is { Reviewing: true, Recovered: true } && call.Name != BuiltinToolNames.BlockPlan)
        {
            var blocked = await plans.BlockPlan("Review still requires work after recovery: " + call.Name);

            return blocked;
        }

        if (session.Current.LastAction == action)
        {
            repeated = session.Current.Repeated + 1;
        }

        if (_blocked.Contains(action) || detector.IsRepeatedCycle(call, action, repeated))
        {
            return Reason.RepeatedAction;
        }

        session.Current = session.Current with
        {
            Pending = call,
            Repeated = repeated,
            LastAction = action
        };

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
        var metrics = session.Current.Metrics;

        var toolStart = Stopwatch.GetTimestamp();

        var output = await invocation.ExecuteTool(call, visible);

        if (output.Uncertain)
        {
            await events.ToolEvent("tool_error", call, output);

            return output;
        }

        if (output.Denied)
        {
            _blocked.Add(action);
        }

        metrics = metrics with
        {
            ExternalTicks = metrics.ExternalTicks + Stopwatch.GetElapsedTime(toolStart).Ticks,
            Actions = metrics.Actions + 1,
            ToolErrors = metrics.ToolErrors + (output.Failed ? 1 : 0),
            Denials = metrics.Denials + (output.Denied ? 1 : 0)
        };

        session.Current = history.RecordToolResult(call, action, output, metrics, budget);

        if (output.ApprovalRefused)
        {
            plans.RecordBlock(output.Text);
        }

        await session.SaveAsync(CancellationToken.None);

        if (output.ApprovalRefused && session.Current.Plan != null)
        {
            await plans.NotifyPlan();
        }

        await events.ToolEvent(output.Failed ? "tool_error" : "tool_result", call, output);

        return output;
    }
}
