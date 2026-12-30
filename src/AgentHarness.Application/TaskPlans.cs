using AgentHarness.Ports.Outbound;
using AgentHarness.Domain;

namespace AgentHarness.Application;

/// <summary>Changes only the unfinished portion of a task.</summary>
public static class TaskPlans
{
    internal const int MaximumStepLength = 240;

    internal static bool CanAnswerDirectly(State state)
    {
        if (state.Request.Planning != PlanningMode.BeforeWork || state.Plan is not { Items.Length: 0, Blocker: null })
        {
            return false;
        }

        bool eligible = state.Pending == null && state.Metrics.Denials <= state.AcknowledgedDenials &&
            CompletionEvaluator.OnlySuccessfulInspections(state);

        bool optional = state.History.IsEmpty || state.Request.Requirements.IsEmpty;

        bool allowed = eligible && optional;

        return allowed;
    }

    /// <summary>Creates an empty checklist.</summary>
    public static TaskPlan Create()
    {
        TaskPlan plan = new([]);

        return plan;
    }

    /// <summary>Applies one operation against the cursor seen by the model.</summary>
    public static TaskPlan Apply(IModelProtocol protocol, TaskPlan plan, int expectedCursor, Call call)
    {
        if (plan.Cursor != expectedCursor || plan.Blocker != null)
        {
            throw new ArgumentException("The current step changed. Check the checklist.");
        }

        if (call.Name == BuiltinToolNames.CompleteStep && plan.Cursor < plan.Items.Length)
        {
            var next = plan with
            {
                Cursor = plan.Cursor + 1
            };

            return next;
        }

        string allowed = plan.Items.Length == 0 ? BuiltinToolNames.CreatePlan : BuiltinToolNames.AmendPlan;

        bool exhausted = plan.Reviewing && plan.Recovered;

        if (call.Name != allowed || exhausted)
        {
            throw new ArgumentException("This checklist operation is unavailable.");
        }

        var result = ReplaceRemaining(plan, protocol.ReadList(call, "steps"));

        return result;
    }

    private static TaskPlan ReplaceRemaining(TaskPlan plan, string[] items)
    {
        var steps = items.Select(item => item.Trim()).ToArray();

        bool invalid = steps.Any(s => s.Length is 0 or > MaximumStepLength);

        if (invalid || steps.Length == 0 || steps.Length + plan.Cursor > 20)
        {
            throw new ArgumentException("Use 1 to 20 short steps of at most 240 characters each.");
        }

        if (plan.Items.Skip(plan.Cursor).SequenceEqual(steps))
        {
            throw new ArgumentException("No change. Perform the current step.");
        }

        var result = plan with
        {
            Items = [.. plan.Items.Take(plan.Cursor), .. steps],
            Recovered = plan.Recovered || plan.Reviewing
        };

        return result;
    }
}
