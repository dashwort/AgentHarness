using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>The persisted state of an agent session.</summary>
public record State(Request Request, string Permissions, string Model, ImmutableArray<Message> History,
    ImmutableArray<string> Discovered, Metrics Metrics, Call? Pending = null, Reason? Stop = null,
    string Answer = "", string? LastAction = null, int Repeated = 0, string Decisions = "", string Unresolved = "")
{
    /// <summary>Number of earlier observations excluded from verification after continuation.</summary>
    public int EvidenceStart
    {
        get; init;
    }

    /// <summary>Final project observation for the current verification scope.</summary>
    public WorkspaceSnapshot? FinalWorkspace
    {
        get; init;
    }

    /// <summary>Gets the cumulative denial count acknowledged by the operator.</summary>
    public int AcknowledgedDenials
    {
        get; init;
    }

    /// <summary>Gets explicit recovery decisions, including incremental budget increases.</summary>
    public ImmutableArray<RecoveryDecision> Recoveries
    {
        get; init;
    } = [];

    /// <summary>Gets the number of observer notifications that failed during execution.</summary>
    public int DroppedEvents
    {
        get; init;
    }

    /// <summary>Gets the observed actions, separate from conversational history.</summary>
    public ImmutableArray<Evidence> Evidence
    {
        get; init;
    } = [];

    /// <summary>Gets the independently determined result when execution stops.</summary>
    public TaskOutcome? Outcome
    {
        get; init;
    }

    /// <summary>Gets the task plan when plan enforcement is enabled.</summary>
    public TaskPlan? Plan
    {
        get; init;
    }

    /// <summary>Gets the applicable workspace instruction files.</summary>
    public string[] InstructionFiles
    {
        get; init;
    } = [];

    /// <summary>Host ceilings in force at the last execution.</summary>
    public Limits? HostLimits
    {
        get; init;
    }

    /// <summary>Operator choices valid for the current checkpoint.</summary>
    public ImmutableArray<RecoveryAction> AllowedRecovery => SessionRecovery.Allowed(this);

    /// <summary>Trusted guidance for the next model turn.</summary>
    public RuntimeReminder Reminder
    {
        get; init;
    }

    /// <summary>Monotonic state revision used for recovery decisions.</summary>
    public long Revision
    {
        get; init;
    }

    /// <summary>The operation recorded before dispatch.</summary>
    public Operation? PendingOperation
    {
        get; init;
    }

    /// <summary>Last committed private task files.</summary>
    public string? ExtensionSnapshot
    {
        get; init;
    }

    /// <summary>Diagnostic text for an operation with unknown effects.</summary>
    public string PendingDetail
    {
        get; init;
    } = "";

    /// <summary>Totals before a physical attempt awaiting settlement.</summary>
    public Metrics? ReservationBase
    {
        get; init;
    }

    /// <summary>Only terminal outcomes release the private task files.</summary>
    public bool IsClosed => Stop == Reason.Abandoned || CompletedSuccessfully;

    private bool CompletedSuccessfully => Stop == Reason.Completed && !UnresolvedOutcome;

    /// <summary>Whether a caller may continue without first resolving a pending operation or refusal.</summary>
    public bool CanResume => !IsClosed && Pending == null && !Blocked;

    private bool Blocked => Plan?.Blocker != null || NeedsDecision || Stop == Reason.ConfigurationChanged;

    private bool NeedsDecision => Stop is Reason.ActionDenied or Reason.PlanBlocked or Reason.AmbiguousAction;

    /// <summary>Whether a confirmed inspection can continue without a workspace review.</summary>
    public bool CanResumeWithoutReview
    {
        get
        {
            if (!CanResume || PendingOperation != null || !Request.Requirements.IsEmpty)
            {
                return false;
            }

            bool observed = Evidence.Any(item => item.Effect == ToolEffect.Inspect);

            bool safe = observed && CompletionEvaluator.OnlySuccessfulInspections(this);

            return safe;
        }
    }

    /// <summary>Whether retrying incomplete work could repeat a change.</summary>
    public bool RequiresWorkspaceReview => Pending != null || HasChangesToReview;

    private bool HasChangesToReview => Incomplete && Evidence.Any(Changed);

    private bool Incomplete => Stop != Reason.Completed || UnresolvedOutcome;

    private bool UnresolvedOutcome => Outcome is TaskOutcome.Partial or TaskOutcome.Failed or TaskOutcome.Blocked;

    private static bool Changed(Evidence item)
    {
        bool possible = item.Effect is ToolEffect.Write or ToolEffect.Command or ToolEffect.Unknown;

        bool rejected = item.Result is ToolResultCode.Denied or ToolResultCode.InvalidArguments;

        bool changed = possible && !rejected;

        return changed;
    }
}
