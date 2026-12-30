using System.Collections.Immutable;
using AgentHarness.Domain;
using AgentHarness.Ports.Inbound;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

internal sealed class ToolInvocation(SessionCheckpoint session, IToolExecutor executor,
    IContextManager context, PlanCoordinator plans, IModelProtocol protocol)
{
    internal async Task<Output> ExecuteTool(Call call, ImmutableArray<Tool> visible)
    {
        try
        {
            if (!protocol.Valid(call))
            {
                var invalid = Output.Invalid("Expected JSON object arguments.");

                return invalid;
            }

            var tool = visible.FirstOrDefault(candidate => candidate.Name == call.Name);

            var instructions = PrepareInstructions(call, tool);

            if (instructions != null)
            {
                return instructions;
            }

            var planResult = plans.HandlePlanCall(call, tool);

            if (planResult != null)
            {
                return planResult;
            }

            if (tool == null)
            {
                string help = "Tool unavailable. Choose an available tool or report the restriction.";

                var discovery = visible.FirstOrDefault(t => t.Registration.Purpose == ToolPurpose.Discover);

                if (discovery != null)
                {
                    help = $"Unknown tool. Use {discovery.Name} to check availability.";
                }

                var unknown = Output.Invalid(help, denied: true);

                return unknown;
            }

            var output = await Invoke(call);

            return output;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            var failed = new Output(error.Message, OutputKind.Failure);

            return failed;
        }
    }

    private async ValueTask<Output> Invoke(Call call)
    {
        try
        {
            var output = await executor.ExecuteAsync(call, session.Token);

            return output;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            var unknown = Output.Unknown("The tool stopped without reporting its result.");

            return unknown;
        }
    }

    private Output? PrepareInstructions(Call call, Tool? tool)
    {
        if (context is not IWorkspaceContext workspace || tool?.Registration.Workspace != true)
        {
            return null;
        }

        string[] applicable = workspace.InstructionFiles(call);

        bool added = applicable.Any(file => file != "AGENTS.md" && !session.Current.InstructionFiles.Contains(file));

        session.Apply(new InstructionsSelected(applicable));

        if (added)
        {
            var review = new Output("Workspace instructions changed. Review the applicable AGENTS.md in the next context, then retry.", OutputKind.Failure);

            return review;
        }

        return null;
    }
}
