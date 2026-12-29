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

            var instructions = PrepareInstructions(call, visible);

            if (instructions != null)
            {
                return instructions;
            }

            var tool = visible.FirstOrDefault(candidate => candidate.Name == call.Name);

            var planResult = await plans.HandlePlanCall(call, tool);

            if (planResult != null)
            {
                return planResult;
            }

            if (tool == null)
            {
                string help = "Tool unavailable. Choose an available tool or report the restriction.";

                if (visible.Any(t => t.Name == BuiltinToolNames.SearchTools))
                {
                    help = "Unknown tool. Use search_tools to check availability.";
                }

                var unknown = Output.Invalid(help, denied: true);

                return unknown;
            }

            var output = await Invoke(call);

            return output;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            var failed = new Output(error.Message, true);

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
            var unknown = new Output("The tool stopped without reporting its result.", Failed: true)
            {
                Uncertain = true
            };

            return unknown;
        }
    }

    private Output? PrepareInstructions(Call call, ImmutableArray<Tool> visible)
    {
        if (context is not IWorkspaceContext workspace || !visible.Any(t => t.Name == call.Name))
        {
            return null;
        }

        string[] files = [BuiltinToolNames.ReadFile, BuiltinToolNames.WriteFile, BuiltinToolNames.EditFile,
            BuiltinToolNames.ListDirectory, BuiltinToolNames.SearchContent];

        if (!files.Contains(call.Name))
        {
            return null;
        }

        string[] applicable = workspace.InstructionFiles(call);

        bool added = applicable.Any(file => file != "AGENTS.md" && !session.Current.InstructionFiles.Contains(file));

        session.Current = session.Current with
        {
            InstructionFiles = applicable
        };

        if (added)
        {
            var review = new Output("Workspace instructions changed. Review the applicable AGENTS.md in the next context, then retry.", true);

            return review;
        }

        return null;
    }
}
