namespace AgentHarness.Domain;

/// <summary>The result of a tool or code execution.</summary>
public record Output(string Text, bool Failed = false, string? Reference = null, bool Denied = false,
    int? ExitCode = null, string? Stdout = null, string? Stderr = null, bool TimedOut = false, bool Truncated = false)
{
    /// <summary>Whether execution may have changed resources without returning a known result.</summary>
    public bool Uncertain
    {
        get; init;
    }

    /// <summary>Gets identifiers returned by tool discovery independently of display formatting.</summary>
    public string[] Discovered
    {
        get; init;
    } = [];

    private bool InvalidArguments
    {
        get; init;
    }

    /// <summary>Reports a rejected tool name or arguments before execution.</summary>
    public static Output Invalid(string message, bool denied = false)
    {
        var result = new Output(message, Failed: true, Denied: denied)
        {
            InvalidArguments = true
        };

        return result;
    }

    /// <summary>Gets the result used for evidence and control flow.</summary>
    public ToolResultCode Code
    {
        get
        {
            if (Uncertain)
            {
                return ToolResultCode.Unknown;
            }

            if (InvalidArguments)
            {
                return ToolResultCode.InvalidArguments;
            }

            if (Denied)
            {
                return ToolResultCode.Denied;
            }

            if (TimedOut)
            {
                return ToolResultCode.Timeout;
            }

            var result = Failed ? ToolResultCode.Failure : ToolResultCode.Success;

            return result;
        }
    }

    /// <summary>Signals a terminal refusal requiring a new user decision.</summary>
    public bool ApprovalRefused
    {
        get; init;
    }
}
