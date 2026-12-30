using AgentHarness.Domain;

namespace AgentHarness.Application;

internal static class PlanGuidance
{
    private static string InitialGuidance(State state)
    {
        string intro = "Task plan: First call create_plan.";

        if (TaskPlans.CanAnswerDirectly(state))
        {
            intro = "Answer conversation and read-only questions directly. Inspect first when needed. Call create_plan before changes or commands.";
        }

        if (state.Request.Planning == PlanningMode.BeforeWork)
        {
            string operations = intro + " Permitted changes and commands appear ONLY AFTER create_plan. " +
                "They are listed in create_plan. Do not search for them. Use exact tool_name and path or command per step.";

            return operations;
        }

        string initial = intro + " Include every requested outcome, including checks after changes. " +
            "Use one short step per deliverable. Combine related actions. Never add a reporting step. " +
            "Permitted commands and edits appear after planning.";

        return initial;
    }

    internal static string Describe(TaskPlan plan, State state)
    {
        const string checklist = "Task plan:";

        if (plan.Items.Length == 0)
        {
            var initial = InitialGuidance(state);

            return initial;
        }

        if (plan.Reviewing)
        {
            string review = checklist + "\nReview the original request and corrections against actual results in order. " +
                "Check for omissions and errors. Use successful tool results as evidence for those operations. A plan alone is not proof. ";

            review += "Earlier tool observations still apply during review. Run remaining required commands exactly as listed before reporting completion. ";

            if (state.Request.Planning == PlanningMode.BeforeWork)
            {
                review += "Use available inspections directly if needed. Do not repeat successful work. ";
            }

            if (!plan.Recovered)
            {
                review += "For missing work use amend_plan once to make the necessary tools available. ";
            }

            review += "If blocked, call block_plan with a reason. Otherwise answer in the requested format. Do not invent extra checks or claim unperformed verification. Distinguish child failures from launcher exit codes.";

            return review;
        }

        if (state.Request.Planning == PlanningMode.BeforeWork)
        {
            string next = checklist + $"\nExecute operation {plan.Cursor + 1} of {plan.Items.Length} now. " +
                "Progress advances automatically on a matching success. Never repeat finished operations. " +
                "Use amend_plan to correct remaining operations or block_plan if blocked.";

            return next;
        }

        string active = checklist + $"\nCurrent step {plan.Cursor + 1} of {plan.Items.Length}. Earlier steps are done. " +
            "Use prior results and avoid repeating finished work. Call complete_step once per finished step. " +
            "Close any reporting step when ready to answer. Only amend_plan if remaining work changes. " +
            "If blocked, call block_plan with the reason.";

        return active;
    }
}
