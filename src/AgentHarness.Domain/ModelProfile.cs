namespace AgentHarness.Domain;

/// <summary>Model-specific context and tool budgets.</summary>
public record ModelProfile(int Window = 32768, int Output = Limits.DefaultOutput, int ToolChars = 1800,
    int CompactAt = 85, int CompactTo = 65)
{
    /// <summary>Applies the profile to session limits.</summary>
    public Limits Apply(Limits limits)
    {
        if (HasInvalidBudget() || HasInvalidCompaction())
        {
            throw new ArgumentException("Invalid model profile limits.");
        }

        var updated = limits with
        {
            Context = Window,
            Output = Output,
            ToolChars = ToolChars,
            CompactAt = CompactAt,
            CompactTo = CompactTo
        };

        return updated;
    }

    private bool HasInvalidBudget()
    {
        bool invalid = Window <= 0 || Output <= 0 || ToolChars <= 0;

        return invalid;
    }

    private bool HasInvalidCompaction()
    {
        bool invalid = CompactTo <= 0 || CompactTo >= CompactAt || CompactAt > 100;

        return invalid;
    }
}
