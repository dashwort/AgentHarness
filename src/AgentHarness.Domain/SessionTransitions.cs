using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>Applies facts in session order. Only this transition publishes a new revision.</summary>
public static class SessionTransitions
{
    /// <summary>Reassembles and validates saved state without applying new facts or advancing the revision.</summary>
    public static State Restore(State snapshot, ImmutableArray<Message> history,
        ImmutableArray<Evidence> evidence, ImmutableArray<RecoveryDecision> recoveries)
    {
        var restored = snapshot with
        {
            History = history,
            Evidence = evidence,
            Recoveries = recoveries
        };

        EvidenceRules.ValidateStored(restored);

        return restored;
    }

    /// <summary>Creates the first session revision and its optional checklist.</summary>
    public static State Start(Request request, string permissions, string model, string? snapshot, Limits? hostLimits = null)
    {
        TaskPlan? plan = null;

        if (request.Planning is PlanningMode.BeforeWork or PlanningMode.Required)
        {
            plan = new([]);
        }

        var state = new State(request, permissions, model, [], [], new())
        {
            Plan = plan,
            HostLimits = hostLimits,
            ExtensionSnapshot = snapshot
        };

        return state;
    }

    /// <summary>Classifies a resume without mutating the saved session.</summary>
    public static State? Stopped(State state, bool changed)
    {
        Reason? stop = state switch
        {
            { Pending: not null } => Reason.AmbiguousAction,
            { IsClosed: true } or { Stop: Reason.ActionDenied } => state.Stop,
            { Plan.Blocker: not null } => Reason.PlanBlocked,
            { Stop: Reason.PlanBlocked } => Reason.PlanBlocked,
            _ when changed => Reason.ConfigurationChanged,
            _ => null
        };

        if (stop == null)
        {
            return null;
        }

        if (stop == state.Stop)
        {
            return state;
        }

        var blocked = state with
        {
            Stop = stop,
            Outcome = TaskOutcome.Blocked
        };

        return blocked;
    }

    /// <summary>Checks preconditions and derives the next immutable snapshot.</summary>
    public static State Apply(State state, SessionFact fact)
    {
        if (fact is RecoveryRequested recovery)
        {
            var resolved = SessionRecovery.Apply(state, recovery.Decision, recovery.At);

            return resolved;
        }

        if (fact is RunFinished finished && state.Stop == finished.Reason)
        {
            return state;
        }

        Validate(state, fact);

        var next = Reduce(state, fact);

        var revised = next with
        {
            Revision = checked(state.Revision + 1)
        };

        return revised;
    }

    private static void Validate(State state, SessionFact fact)
    {
        if (fact is NotificationsDropped)
        {
            return;
        }

        if (state.IsClosed)
        {
            throw new InvalidOperationException("Session is closed.");
        }

        if (state.Stop != null && fact is not RunContinued)
        {
            throw new InvalidOperationException("Resume the stopped session before applying work.");
        }

        ValidateReservation(state, fact);

        bool starts = fact is RunContinued or ActionBegan or UsageReserved;

        bool needsIdle = starts || fact is AnswerSubmitted or UsageReported;

        if (state.Pending != null && needsIdle)
        {
            throw new InvalidOperationException("Resolve the pending operation first.");
        }

        bool requiresAction = fact is ActionObserved or EffectUncertain or InstructionsSelected;

        if (state.Pending == null && requiresAction)
        {
            throw new InvalidOperationException("There is no pending operation.");
        }
    }

    private static void ValidateReservation(State state, SessionFact fact)
    {
        bool settle = fact is UsageReported or RunContinued;

        if (state.ReservationBase == null || settle)
        {
            return;
        }

        if (fact is RunFinished { Reason: not Reason.Completed })
        {
            return;
        }

        throw new InvalidOperationException("Settle the current model attempt first.");
    }

    private static State Reduce(State state, SessionFact fact)
    {
        var next = fact switch
        {
            RunContinued resume => Continue(state, resume.HostLimits),
            ActionBegan start => Begin(state, start),
            ActionObserved result => Record(state, result),
            EffectUncertain unknown => state with { PendingDetail = TextBudget.Clip(unknown.Detail, 800) },
            InstructionsSelected scope => state with { InstructionFiles = scope.Files },
            PlanChanged plan when state.Request.Planning.TracksOperations() => state with { Plan = plan.Plan },
            PlanChanged plan => state with { Plan = plan.Plan, LastAction = null, Repeated = 0 },
            GuidanceRequested reminder => state with { Unresolved = reminder.Text, Reminder = reminder.Reminder },
            WorkBlocked block => Block(state, block.Reason),
            AnswerSubmitted answer => Answer(state, answer.Text),
            UsageReserved reserve => UsageLedger.Reserve(state, reserve.Metrics),
            UsageReported usage => UsageLedger.Commit(state, usage.Metrics),
            RunFinished end => Finish(state, end),
            NotificationsDropped dropped => state with { DroppedEvents = dropped.Count },
            _ => throw new ArgumentOutOfRangeException(nameof(fact))
        };

        return next;
    }

    private static State Continue(State state, Limits? host)
    {
        if (state.Plan?.Blocker != null || state.Stop is Reason.PlanBlocked or Reason.ActionDenied)
        {
            throw new InvalidOperationException("Unblock this session first.");
        }

        var request = state.Request;

        if (host != null)
        {
            request = request with
            {
                Limits = host.OnResume(state.HostLimits, request.Limits ?? new())
            };
        }

        var plan = state.Plan;

        if (plan == null && request.Planning == PlanningMode.BeforeWork)
        {
            plan = new([]);
        }

        var next = state with
        {
            Request = request,
            Plan = plan,
            HostLimits = host ?? state.HostLimits,
            ReservationBase = null,
            EvidenceStart = state.Evidence.Length,
            FinalWorkspace = null,
            LastAction = null,
            Repeated = 0,
            Answer = "",
            Outcome = null,
            Stop = null
        };

        return next;
    }

    private static State Begin(State state, ActionBegan start)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(start.Intent.Id);

        var next = state with
        {
            Pending = start.Call,
            PendingOperation = start.Intent,
            Repeated = start.Repetitions,
            LastAction = start.Key
        };

        return next;
    }

    private static State Record(State state, ActionObserved result)
    {
        var observation = result.Observation;

        EvidenceRules.Validate(state, result);

        var metrics = Account(state.Metrics, result);

        var recorded = observation with
        {
            Action = metrics.Actions,
            ActionKey = state.LastAction,
            Revision = checked(state.Revision + 1)
        };

        var next = state with
        {
            Pending = null,
            PendingOperation = null,
            ExtensionSnapshot = result.Snapshot ?? state.ExtensionSnapshot,
            Evidence = state.Evidence.Add(recorded),
            Metrics = metrics,
            Discovered = result.Discovered,
            History = state.History.Add(result.Request).Add(result.Response),
            Reminder = result.Guidance,
            Unresolved = result.Reminder
        };

        if (result.Refused)
        {
            next = Block(next, observation.ResultText);
        }

        return next;
    }

    private static Metrics Account(Metrics metrics, ActionObserved result)
    {
        var observation = result.Observation;

        var updated = metrics with
        {
            ExternalTicks = metrics.ExternalTicks + result.ElapsedTicks,
            Actions = checked(metrics.Actions + 1),
            ToolErrors = metrics.ToolErrors + (observation.Result == ToolResultCode.Success ? 0 : 1),
            Denials = metrics.Denials + (observation.Denied ? 1 : 0)
        };

        return updated;
    }

    private static State Block(State state, string reason)
    {
        var plan = state.Plan;

        if (plan != null)
        {
            plan = plan with
            {
                Blocker = TextBudget.Clip(reason, 400)
            };
        }

        Reason? stop = null;

        if (state.Pending == null)
        {
            stop = BlockReason(plan);
        }

        var next = state with
        {
            Stop = stop,
            Outcome = TaskOutcome.Blocked,
            Answer = reason,
            Plan = plan
        };

        return next;
    }

    private static Reason BlockReason(TaskPlan? plan)
    {
        var reason = plan == null ? Reason.ActionDenied : Reason.PlanBlocked;

        return reason;
    }

    private static State Answer(State state, string text)
    {
        if (state.Plan is { Reviewing: false } || string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException("An incomplete plan or empty response cannot finish a session.");
        }

        var next = state with
        {
            Answer = text
        };

        return next;
    }

    private static State Finish(State state, RunFinished end)
    {
        bool incomplete = state.Pending != null || string.IsNullOrWhiteSpace(state.Answer);

        if (end.Reason == Reason.Completed && incomplete)
        {
            throw new InvalidOperationException("Cannot complete unfinished work.");
        }

        state = state with
        {
            FinalWorkspace = end.FinalWorkspace
        };

        var outcome = CompletionEvaluator.Evaluate(state, end.Reason);

        bool unresolved = end.Reason == Reason.Completed && outcome == TaskOutcome.Blocked;

        var next = state with
        {
            Stop = unresolved ? Reason.ActionDenied : end.Reason,
            DroppedEvents = end.Dropped,
            Outcome = outcome
        };

        return next;
    }
}
