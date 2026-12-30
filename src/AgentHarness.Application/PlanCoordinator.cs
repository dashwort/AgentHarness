using AgentHarness.Ports.Outbound;
using AgentHarness.Domain;

namespace AgentHarness.Application;

internal sealed class PlanCoordinator(SessionCheckpoint session, SessionEvents events, IModelProtocol protocol, IToolRegistry registry)
{
    internal async Task<Reason?> ReviewAnswer(TaskPlan plan, string answer)
    {
        var current = session.Current;

        if (TaskPlans.CanAnswerDirectly(current))
        {
            session.Apply(new PlanChanged(null));

            var direct = CompleteAnswer(answer);

            return direct;
        }

        if (plan.Reviewing)
        {
            var completed = CompleteAnswer(answer);

            return completed;
        }

        var reminder = plan.Items.Length == 0 ? RuntimeReminder.CreatePlan : RuntimeReminder.CompleteStep;

        if (reminder == RuntimeReminder.CompleteStep && current.Request.Planning == PlanningMode.BeforeWork)
        {
            reminder = RuntimeReminder.PerformStep;
        }

        if (session.Current.Reminder == reminder)
        {
            var unfinished = await BlockPlan("Unfinished checklist. " + answer);

            return unfinished;
        }

        session.Apply(Reminders.Request(reminder));

        await session.SaveAsync(CancellationToken.None);

        return null;
    }

    internal async Task<Reason> BlockPlan(string reason)
    {
        RecordBlock(reason);

        await session.SaveAsync(CancellationToken.None);

        await NotifyPlan();

        return Reason.PlanBlocked;
    }

    internal void RecordBlock(string reason)
    {
        session.Apply(new WorkBlocked(reason));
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

        session.Apply(new AnswerSubmitted(cleaned));

        return Reason.Completed;
    }

    private Output RecordBlocker(Call call)
    {
        var reason = protocol.Get(call, "reason")?.Trim();

        if (string.IsNullOrEmpty(reason) || reason.Length > 400)
        {
            throw new ArgumentException("Provide a reason of 1 to 400 characters.");
        }

        RecordBlock(reason);

        var result = new Output(reason);

        return result;
    }

    internal Output? HandlePlanCall(Call call, Tool? tool)
    {
        if (session.Current.Plan is not TaskPlan plan)
        {
            return null;
        }

        if (BuiltinToolNames.IsPlan(call.Name))
        {
            if (call.ProviderCallId != null && session.Current.History.Any(m => m.Invocation?.ProviderCallId == call.ProviderCallId))
            {
                throw new ArgumentException("Already processed this call.");
            }

            if (call.Name == BuiltinToolNames.BlockPlan)
            {
                var result = RecordBlocker(call);

                return result;
            }

            bool automatic = session.Current.Request.Planning == PlanningMode.BeforeWork;

            if (automatic && call.Name == BuiltinToolNames.CompleteStep)
            {
                throw new ArgumentException("Perform the current operation. It advances only on success.");
            }

            var updated = TaskPlans.Apply(protocol, plan, session.RequestedCursor, call);

            if (automatic)
            {
                OperationPlan.Validate(plan, updated, registry.Tools);
            }

            session.Apply(new PlanChanged(updated));

            string message = "Review requested outcomes.";

            if (!updated.Reviewing)
            {
                message = "Current: " + updated.Items[updated.Cursor];
            }

            var success = new Output(message);

            return success;
        }

        bool premature = plan.Items.Length == 0 && tool?.Effect != ToolEffect.Inspect;

        bool restricted = plan.Reviewing && !SessionTools.AllowedInReview(session.Current, tool, protocol, call);

        if (restricted || premature)
        {
            var denied = new Output("Plan changes and commands first. During review use amend_plan for missing work.", OutputKind.Failure);

            return denied;
        }

        if (!OperationPlan.Allows(session.Current, tool))
        {
            var mismatch = new Output("Perform the current planned operation first or amend_plan.", OutputKind.Failure);

            return mismatch;
        }

        return null;
    }
}
