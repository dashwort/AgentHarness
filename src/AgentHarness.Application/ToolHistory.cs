using System.Collections.Immutable;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

internal sealed class ToolHistory(SessionCheckpoint session, IToolRegistry registry, IModelProtocol protocol)
{
    internal ActionObserved Observe(Call call, string action, Output output, long elapsed, int budget)
    {
        var discovered = DiscoverTools(call, output);

        var result = FormatResult(call, output, budget);

        var reminder = RuntimeReminder.None;

        if (!output.Failed && RepeatedRead(output))
        {
            reminder = RuntimeReminder.Unchanged;
        }

        var request = new Message("assistant", action) { ProviderCallId = call.ProviderCallId };

        var response = new Message("user", result) { Receipt = new(call.Name, output.Code, output.Reference) };

        var fact = new ActionObserved(ObserveAction(call, output), request, response, [.. discovered.TakeLast(10)],
            elapsed, Reminders.Describe(reminder), output.ApprovalRefused, Guidance: reminder);

        return fact;
    }

    private string FormatResult(Call call, Output output, int budget)
    {
        var result = $"{call.Name} {(output.Failed ? "failed" : "ok")}: " +
            TextBudget.Clip(output.Text, Math.Max(100, (int)Math.Min((long)session.Limits.ToolChars + 200, budget / 2)));

        if (output.Reference != null)
        {
            result += $"\nOutput id: {output.Reference}";

            var reader = registry.Tools.FirstOrDefault(t => t.Registration.Purpose == ToolPurpose.ReadOutput);

            if (reader != null)
            {
                result += $" Use {reader.Name} with offset and limit to read more. Negative offsets read from the end.";
            }
        }

        return result;
    }

    private Evidence ObserveAction(Call call, Output output)
    {
        var intent = session.Current.PendingOperation!;

        var evidence = new Evidence(0, call.Name, intent.Effect, intent.Resource, output.Code, output.ExitCode,
            output.Reference, DateTimeOffset.UtcNow)
        {
            OperationId = intent.Id,
            Display = ToolNotice.Describe(session.Current, call, output),
            Invocation = call,
            ProviderCallId = call.ProviderCallId,
            Capability = intent.Capability,
            ResultText = TextBudget.Clip(output.Text, 64000),
            Discoveries = [.. output.Discovered],
            Denied = output.Denied,
            Matches = output.Matches,
            StaleEdit = output.StaleEdit
        };

        return evidence;
    }

    internal Operation Intent(Call call)
    {
        var tool = registry.Tools.FirstOrDefault(candidate => candidate.Name == call.Name);

        var effect = tool?.Effect ?? ToolEffect.Unknown;

        var purpose = tool?.Registration.Purpose ?? ToolPurpose.Other;

        if (PlanTool.IsPlan(call.Name))
        {
            effect = ToolEffect.Control;

            purpose = ToolPurpose.Plan;
        }

        var resource = ToolResources.Select(protocol, call, tool);

        var operation = new Operation(Guid.NewGuid().ToString("N"), effect, resource, call.ProviderCallId, purpose.ToString());

        return operation;
    }

    private bool RepeatedRead(Output output)
    {
        var current = session.Current;

        var prior = current.Evidence.Skip(current.EvidenceStart).LastOrDefault(item => item.ActionKey == current.LastAction);

        bool inspected = prior is { Effect: ToolEffect.Inspect, Result: ToolResultCode.Success };

        bool unchanged = inspected && prior!.ResultText == TextBudget.Clip(output.Text, 64000);

        return unchanged;
    }

    private ImmutableArray<string> DiscoverTools(Call call, Output output)
    {
        var discovered = session.Current.Discovered;

        var reader = registry.Tools.FirstOrDefault(t => t.Registration.Purpose == ToolPurpose.ReadOutput);

        if (output.Reference != null && reader != null && !discovered.Contains(reader.Name))
        {
            discovered = discovered.Add(reader.Name);
        }

        var source = registry.Tools.FirstOrDefault(t => t.Name == call.Name);

        if (source?.Registration.Purpose != ToolPurpose.Discover || output.Failed)
        {
            return discovered;
        }

        foreach (var tool in registry.Tools)
        {
            if (discovered.Contains(tool.Name))
            {
                continue;
            }

            bool found = output.Discovered.Contains(tool.Name, StringComparer.Ordinal);

            if (found)
            {
                discovered = discovered.Add(tool.Name);
            }
        }

        return discovered;
    }
}
