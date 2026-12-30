using AgentHarness.Domain;

namespace AgentHarness.Application;

internal static class Reminders
{
    internal static string Describe(RuntimeReminder reminder)
    {
        var text = reminder switch
        {
            RuntimeReminder.Unchanged => "You already received this unchanged result. Use the existing results to answer if complete.",
            RuntimeReminder.Separate => "Only the first action was attempted. Check its result before requesting remaining actions separately.",
            RuntimeReminder.CreatePlan => "Call create_plan before replying.",
            RuntimeReminder.PerformStep => "Perform the current operation or use block_plan to explain what prevents it.",
            RuntimeReminder.CompleteStep => "Your answer is on hold. If the current step is done or its explanation is ready to present, " +
                "call complete_step now. Otherwise finish the work or call block_plan with the reason.",
            _ => ""
        };

        return text;
    }

    internal static GuidanceRequested Request(RuntimeReminder reminder)
    {
        var fact = new GuidanceRequested(Describe(reminder), reminder);

        return fact;
    }
}
