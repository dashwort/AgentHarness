using System.Collections.Immutable;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Application;

internal sealed class ToolHistory(SessionCheckpoint session, IToolRegistry registry, IModelProtocol protocol)
{
    internal State RecordToolResult(Call call, string action, Output output, Metrics metrics, int budget)
    {
        var discovered = DiscoverTools(call, output);

        var result = FormatResult(call, output, budget);

        var decisions = session.Current.Decisions;

        string unresolved;

        if (output.Failed)
        {
            unresolved = TextBudget.Clip(result, 300);
        }
        else
        {
            decisions = TextBudget.Clip(protocol.Get(call, "decision") ?? session.Current.Decisions, 400);

            unresolved = TextBudget.Clip(protocol.Get(call, "unresolved") ?? "", 300);

            if (RepeatedRead(call, action, result))
            {
                unresolved = "You already received this unchanged result. Use the existing results to answer if complete.";
            }
        }

        var updated = session.Current with
        {
            Pending = null,
            Evidence = session.Current.Evidence.Add(ObserveAction(call, output, metrics.Actions)),
            Metrics = metrics,
            Discovered = [.. discovered.TakeLast(10)],
            History = Append(call, action, result, output),
            Decisions = decisions,
            Unresolved = unresolved
        };

        return updated;
    }

    private string FormatResult(Call call, Output output, int budget)
    {
        var result = $"{call.Name} {(output.Failed ? "failed" : "ok")}: " +
            TextBudget.Clip(output.Text, Math.Max(100, (int)Math.Min((long)session.Limits.ToolChars + 200, budget / 2)));

        if (output.Reference != null)
        {
            result += $"\nOutput id: {output.Reference}";

            if (registry.Tools.Any(t => t.Name == BuiltinToolNames.GetOutput))
            {
                result += " Use get_output with offset and limit to read more. Negative offsets read from the end.";
            }
        }

        return result;
    }

    private ImmutableArray<Message> Append(Call call, string action, string result, Output output)
    {
        var request = new Message("assistant", action) { ProviderCallId = call.ProviderCallId };

        var observation = new Message("user", result) { Receipt = new(call.Name, output.Code, output.Reference) };

        var history = session.Current.History.Add(request).Add(observation);

        return history;
    }

    private Evidence ObserveAction(Call call, Output output, int action)
    {
        var tool = registry.Tools.FirstOrDefault(candidate => candidate.Name == call.Name);

        var effect = tool?.Effect ?? ToolEffect.Unknown;

        if (PlanTool.IsPlan(call.Name))
        {
            effect = ToolEffect.Control;
        }

        string? resource = null;

        if (protocol.Valid(call))
        {
            var key = effect == ToolEffect.Command ? "command" : "path";

            resource = protocol.Get(call, key);
        }

        var evidence = new Evidence(action, call.Name, effect, resource, output.Code, output.ExitCode,
            output.Reference, DateTimeOffset.UtcNow);

        return evidence;
    }

    private bool RepeatedRead(Call call, string action, string result)
    {
        bool read = LoopDetector.IsWorkspaceRead(call.Name);

        if (!read)
        {
            return false;
        }

        for (int i = session.Current.History.Length - 2; i >= 0; i -= 2)
        {
            if (session.Current.History[i].Text == action)
            {
                bool unchanged = session.Current.History[i + 1].Text == result;

                return unchanged;
            }
        }

        return false;
    }

    private ImmutableArray<string> DiscoverTools(Call call, Output output)
    {
        var discovered = session.Current.Discovered;

        if (!output.Failed && call.Name != BuiltinToolNames.SearchTools && CanOfferDiscovery(discovered))
        {
            discovered = discovered.Add(BuiltinToolNames.SearchTools);
        }

        if (output.Reference != null && registry.Tools.Any(t => t.Name == BuiltinToolNames.GetOutput) &&
            !discovered.Contains(BuiltinToolNames.GetOutput))
        {
            discovered = discovered.Add(BuiltinToolNames.GetOutput);
        }

        if (call.Name != BuiltinToolNames.SearchTools || output.Failed)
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

    private bool CanOfferDiscovery(ImmutableArray<string> discovered)
    {
        if (discovered.Contains(BuiltinToolNames.SearchTools))
        {
            return false;
        }

        bool enabled = registry.Tools.Any(t => t.Name == BuiltinToolNames.SearchTools && !t.Initial);

        bool optional = registry.Tools.Any(t => !t.Initial && t.Name != BuiltinToolNames.GetOutput &&
            t.Name != BuiltinToolNames.SearchTools);

        bool available = enabled && optional;

        return available;
    }
}
