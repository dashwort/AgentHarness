namespace AgentHarness.Domain;

/// <summary>Checks structured observations at dispatch and before rehydration.</summary>
public static class EvidenceRules
{
    internal static void Validate(State state, ActionObserved result)
    {
        var item = result.Observation;

        var intent = state.PendingOperation ?? throw new InvalidOperationException("Missing operation identity.");

        bool target = item.OperationId == intent.Id && item.Resource == intent.Resource && item.Tool == state.Pending?.Name;

        bool kind = item.Effect == intent.Effect && item.Capability == intent.Capability;

        bool source = item.Invocation == state.Pending && item.ProviderCallId == intent.ProviderCallId;

        if (!target || !kind || !source)
        {
            throw new InvalidOperationException("Observation does not match the pending intent.");
        }

        if (item.Result is ToolResultCode.Unknown or ToolResultCode.Timeout)
        {
            throw new InvalidOperationException("An uncertain operation must remain pending.");
        }

        bool refused = result.Refused && !item.Denied;

        if (Invalid(item) || result.ElapsedTicks < 0 || refused)
        {
            throw new InvalidOperationException("Inconsistent action result.");
        }
    }

    private static bool Invalid(Evidence item)
    {
        bool restricted = item.Result is ToolResultCode.InvalidArguments or ToolResultCode.Denied;

        bool inconsistent = item.Denied && !restricted;

        bool denial = item.Result == ToolResultCode.Denied && !item.Denied;

        bool invalid = inconsistent || denial || InvalidDetails(item);

        return invalid;
    }

    private static bool InvalidDetails(Evidence item)
    {
        bool command = item.Effect == ToolEffect.Command;

        bool untrusted = command && item.Capability != nameof(ToolPurpose.Execute);

        bool mismatch = item.ExitCode switch
        {
            null => false,
            0 => item.Result != ToolResultCode.Success,
            _ => item.Result != ToolResultCode.Failure
        };

        bool invalid = mismatch || untrusted;

        return invalid;
    }

    /// <summary>Rejects contradictory or incomplete checkpoint entries.</summary>
    public static void ValidateStored(State state)
    {
        bool pending = (state.Pending == null) != (state.PendingOperation == null);

        bool incomplete = state.Stop == Reason.Completed && state.Pending != null;

        bool scope = state.EvidenceStart < 0 || state.EvidenceStart > state.Evidence.Length;

        if (pending || incomplete || scope)
        {
            throw new InvalidDataException("Checkpoint contains inconsistent pending work or evidence scope.");
        }

        if (state.PendingOperation != null && string.IsNullOrWhiteSpace(state.PendingOperation.Id))
        {
            throw new InvalidDataException("Missing pending operation identity.");
        }

        bool open = state.Outcome is null or TaskOutcome.Blocked;

        if (state.Pending != null && !open)
        {
            throw new InvalidDataException("Pending work cannot have a completed outcome.");
        }

        ValidateItems(state);

        ValidateDecisions(state);

        if (state.Stop != null && state.Outcome != CompletionEvaluator.Evaluate(state, state.Stop.Value))
        {
            throw new InvalidDataException("Outcome does not match the recorded stop and evidence.");
        }
    }

    private static void ValidateDecisions(State state)
    {
        if (state.Recoveries.IsEmpty)
        {
            return;
        }

        var ids = new HashSet<string>(state.Recoveries.Length);

        foreach (var decision in state.Recoveries)
        {
            if (string.IsNullOrWhiteSpace(decision?.DecisionId) || !ids.Add(decision.DecisionId))
            {
                throw new InvalidDataException("Missing or duplicate recovery decision identity.");
            }
        }
    }

    private static void ValidateItems(State state)
    {
        var ids = new HashSet<string>(state.Evidence.Length);

        int action = 0;

        long revision = 0;

        foreach (var item in state.Evidence)
        {
            if (item == null)
            {
                throw new InvalidDataException("Missing recorded action.");
            }

            bool order = item.Action != ++action || item.Revision > state.Revision || item.Revision <= revision;

            revision = item.Revision;

            bool identity = string.IsNullOrWhiteSpace(item.OperationId) || !ids.Add(item.OperationId);

            bool invocation = item.Invocation?.Name != item.Tool || !Enum.IsDefined(item.Effect) || !Enum.IsDefined(item.Result);

            bool invalid = Invalid(item) || invocation;

            if (invalid || order || identity)
            {
                throw new InvalidDataException("Invalid recorded action.");
            }
        }

        if (action != state.Metrics.Actions || ids.Contains(state.PendingOperation?.Id ?? ""))
        {
            throw new InvalidDataException("Action count or pending identity does not match the receipt history.");
        }
    }
}
