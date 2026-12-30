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

        if (reminder == RuntimeReminder.CompleteStep && current.Request.Planning.TracksOperations())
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
        var plan = session.Current.Plan;

        if (plan == null)
        {
            if (session.Current.Request.Planning != PlanningMode.Optional || tool != PlanTool.Optional)
            {
                return null;
            }

            plan = TaskPlans.Create();
        }

        if (BuiltinToolNames.IsPlan(call.Name))
        {
            var result = UpdatePlan(call, plan);

            return result;
        }

        bool premature = plan.Items.Length == 0 && tool?.Effect != ToolEffect.Inspect;

        bool restricted = plan.Reviewing && !SessionTools.AllowedInReview(session.Current, tool, protocol, call);

        if (restricted || premature)
        {
            var denied = new Output("Plan changes and commands first. During review use amend_plan for missing work.", OutputKind.Failure);

            return denied;
        }

        if (OperationPlan.RepeatsDirectAction(session.Current))
        {
            var repeated = new Output("This action already succeeded before planning. Amend the remaining work.", OutputKind.Failure);

            return repeated;
        }

        if (!OperationPlan.Allows(session.Current, tool))
        {
            var mismatch = Mismatch(plan, tool);

            return mismatch;
        }

        return null;
    }

    private Output Mismatch(TaskPlan plan, Tool? tool)
    {
        string help = "Perform the current planned operation first or amend_plan.";

        var resource = session.Current.PendingOperation?.Resource;

        bool file = tool?.Registration.Purpose is ToolPurpose.Create or ToolPurpose.Edit;

        string step = tool?.Name + " " + resource;

        bool fits = resource != null && step.Length <= TaskPlans.MaximumStepLength;

        if (file && fits && session.Current.Request.Planning == PlanningMode.Optional)
        {
            var actual = protocol.Encode(step);

            var expected = protocol.Encode(plan.Items[plan.Cursor]);

            help = $"No file changed. Planned {expected}, attempted {actual}. " +
                $"If the attempted path is correct, call amend_plan with {actual} and all remaining steps. " +
                "For each file step include only the tool name and exact path. Omit descriptions and content.";
        }

        var failure = new Output(help, OutputKind.Failure);

        return failure;
    }

    private Output UpdatePlan(Call call, TaskPlan plan)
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

        bool automatic = session.Current.Request.Planning.TracksOperations();

        if (automatic && call.Name == BuiltinToolNames.CompleteStep)
        {
            throw new ArgumentException("Perform the current operation. It advances only on success.");
        }

        var updated = TaskPlans.Apply(protocol, plan, session.RequestedCursor, call);

        if (automatic)
        {
            var allowed = registry.Tools;

            if (session.Current.Request.Planning == PlanningMode.Optional)
            {
                allowed = SessionTools.Available(session.Current, registry);
            }

            OperationPlan.Validate(plan, updated, allowed);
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
}
