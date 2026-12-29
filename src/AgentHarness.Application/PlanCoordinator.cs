using AgentHarness.Ports.Outbound;
using AgentHarness.Domain;

namespace AgentHarness.Application;

internal sealed class PlanCoordinator(SessionCheckpoint session, SessionEvents events, IModelProtocol protocol)
{
    internal async Task<Reason?> ReviewAnswer(TaskPlan plan, string answer)
    {
        var current = session.Current;

        if (current.Request.Planning == PlanningMode.BeforeWork && plan.Items.Length == 0 && current.History.IsEmpty)
        {
            session.Current = current with
            {
                Plan = null
            };

            var direct = CompleteAnswer(answer);

            return direct;
        }

        if (plan.Reviewing)
        {
            var completed = CompleteAnswer(answer);

            return completed;
        }

        string reminder = "Call create_plan before replying.";

        if (plan.Items.Length > 0)
        {
            reminder = "Your answer is on hold. If the current step is done or its explanation is ready to present, " +
                "call complete_step now. Otherwise finish the work or call block_plan with the reason.";
        }

        if (session.Current.Unresolved == reminder)
        {
            var unfinished = await BlockPlan("Unfinished checklist. " + answer);

            return unfinished;
        }

        session.Current = session.Current with
        {
            Unresolved = reminder
        };

        await session.SaveAsync(CancellationToken.None);

        return null;
    }

    internal async Task<Reason> BlockPlan(string reason)
    {
        RecordBlock(reason);

        await NotifyPlan();

        return Reason.PlanBlocked;
    }

    internal void RecordBlock(string reason)
    {
        var plan = session.Current.Plan;

        if (plan != null)
        {
            plan = plan with
            {
                Blocker = TextBudget.Clip(reason, 400)
            };
        }

        session.Current = session.Current with
        {
            Stop = plan == null ? Reason.ActionDenied : Reason.PlanBlocked,
            Outcome = TaskOutcome.Blocked,
            Answer = reason,
            Plan = plan
        };
    }

    internal async ValueTask NotifyPlan()
    {
        await events.Observe(new(session.Current.Request.Id, "plan")
        {
            Plan = session.Current.Plan
        });
    }

    internal Reason CompleteAnswer(string answer)
    {
        if (string.IsNullOrWhiteSpace(answer))
        {
            return Reason.ModelError;
        }

        string cleaned = ReplyFormatting.CleanAnswer(answer, session.Current.Request.Objective);

        session.Current = session.Current with
        {
            Answer = cleaned
        };

        return Reason.Completed;
    }

    private async Task<Output> RecordBlocker(Call call)
    {
        var reason = protocol.Get(call, "reason")?.Trim();

        if (string.IsNullOrEmpty(reason) || reason.Length > 400)
        {
            throw new ArgumentException("Provide a reason of 1 to 400 characters.");
        }

        await BlockPlan(reason);

        var result = new Output(reason);

        return result;
    }

    internal async Task<Output?> HandlePlanCall(Call call, Tool? tool)
    {
        if (session.Current.Plan is not TaskPlan plan)
        {
            return null;
        }

        if (PlanTool.IsPlan(call.Name))
        {
            if (call.ProviderCallId != null && session.Current.History.Any(m => m.ProviderCallId == call.ProviderCallId))
            {
                throw new ArgumentException("Already processed this call.");
            }

            if (call.Name == BuiltinToolNames.BlockPlan)
            {
                var result = await RecordBlocker(call);

                return result;
            }

            var updated = TaskPlans.Apply(protocol, plan, session.RequestedCursor, call);

            session.Current = session.Current with
            {
                Plan = updated,
                LastAction = null,
                Repeated = 0
            };

            await NotifyPlan();

            string message = "Review requested outcomes.";

            if (!updated.Reviewing)
            {
                message = "Current: " + updated.Items[updated.Cursor];
            }

            var success = new Output(message);

            return success;
        }

        bool premature = plan.Items.Length == 0 && tool?.Effect != ToolEffect.Inspect;

        if (plan.Reviewing || premature)
        {
            var denied = new Output("Create a plan before work. During review use amend_plan for missing work.", true);

            return denied;
        }

        return null;
    }
}
