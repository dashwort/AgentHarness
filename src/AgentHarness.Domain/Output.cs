using System.Collections.Immutable;

namespace AgentHarness.Domain;

/// <summary>One tool disposition with optional diagnostics.</summary>
public sealed record Output
{
    /// <summary>Builds one checked disposition with optional process diagnostics.</summary>
    public Output(string Text, OutputKind Kind = OutputKind.Success, string? Reference = null, int? ExitCode = null,
        bool TimedOut = false, bool Truncated = false)
    {
        bool mismatch = TimedOut && Kind != OutputKind.Uncertain;

        bool invalid = ExitCode switch
        {
            null => false,
            0 => Kind != OutputKind.Success,
            _ => Kind != OutputKind.Failure
        };

        if (!Enum.IsDefined(Kind) || mismatch || invalid)
        {
            throw new ArgumentException("Inconsistent tool disposition.");
        }

        this.Text = Text;

        this.Reference = Reference;

        this.ExitCode = ExitCode;

        this.TimedOut = TimedOut;

        this.Truncated = Truncated;

        this.Kind = Kind;
    }

    /// <summary>Gets the sole outcome of the request.</summary>
    public OutputKind Kind
    {
        get;
    }

    /// <summary>Gets the display payload.</summary>
    public string Text
    {
        get; init;
    }

    /// <summary>Gets an optional output handle.</summary>
    public string? Reference
    {
        get; init;
    }

    /// <summary>Gets the actual process exit status.</summary>
    public int? ExitCode
    {
        get;
    }

    /// <summary>Gets standard output.</summary>
    public string? Stdout
    {
        get; init;
    }

    /// <summary>Gets standard error.</summary>
    public string? Stderr
    {
        get; init;
    }

    /// <summary>Indicates a command deadline.</summary>
    public bool TimedOut
    {
        get;
    }

    /// <summary>Indicates clipped diagnostics.</summary>
    public bool Truncated
    {
        get;
    }

    /// <summary>True unless success was observed.</summary>
    public bool Failed => Kind != OutputKind.Success;

    /// <summary>Whether dispatch was prohibited.</summary>
    public bool Denied => Kind is OutputKind.Denied or OutputKind.Refused or OutputKind.Restricted;

    /// <summary>Whether effects require operator review.</summary>
    public bool Uncertain => Kind == OutputKind.Uncertain;

    /// <summary>Whether the operator declined approval.</summary>
    public bool ApprovalRefused => Kind == OutputKind.Refused;

    /// <summary>Identifiers returned by discovery.</summary>
    public string[] Discovered
    {
        get; init;
    } = [];

    /// <summary>Indicates a failed exact replacement.</summary>
    public bool StaleEdit
    {
        get; init;
    }

    /// <summary>Bounded structured search hits.</summary>
    public ImmutableArray<SearchMatch> Matches
    {
        get; init;
    } = [];

    /// <summary>Machine-readable observation.</summary>
    public ToolResultCode Code => Kind switch
    {
        OutputKind.Invalid or OutputKind.Restricted => ToolResultCode.InvalidArguments,
        OutputKind.Denied or OutputKind.Refused => ToolResultCode.Denied,
        OutputKind.Uncertain when TimedOut => ToolResultCode.Timeout,
        OutputKind.Uncertain => ToolResultCode.Unknown,
        OutputKind.Success => ToolResultCode.Success,
        _ => ToolResultCode.Failure
    };

    /// <summary>Creates a failed result before dispatch.</summary>
    public static Output Invalid(string message, bool denied = false)
    {
        var result = new Output(message, denied ? OutputKind.Restricted : OutputKind.Invalid);

        return result;
    }

    /// <summary>Creates a known failure.</summary>
    public static Output Failure(string text)
    {
        var result = new Output(text, OutputKind.Failure);

        return result;
    }

    /// <summary>Records a rejection at the policy or user boundary.</summary>
    public static Output Reject(string text, bool refused)
    {
        var result = new Output(text, refused ? OutputKind.Refused : OutputKind.Denied);

        return result;
    }

    /// <summary>Records an interrupted operation with unknown effects.</summary>
    public static Output Unknown(string text)
    {
        var result = new Output(text, OutputKind.Uncertain);

        return result;
    }
}
