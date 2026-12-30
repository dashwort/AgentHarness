namespace AgentHarness.Domain;

/// <summary>Admits and charges one physical generation request, including a retry or fallback.</summary>
public sealed record AttemptBudget(Limits Limits, Capabilities Provider, int PromptTokens)
{
    /// <summary>Reserves room for the prompt before offering any output tokens.</summary>
    public (Reason? Stop, int Output) Admit(Metrics usage, int desired)
    {
        var available = (long)Limits.Tokens - usage.InputTokens - usage.OutputTokens - PromptTokens;

        if (available <= 0)
        {
            var exhausted = ((Reason?)Reason.TokenLimit, 0);

            return exhausted;
        }

        int window = Math.Min(Provider.Window, Limits.Context);

        int maximum = Math.Min(Math.Min(desired, Limits.Output), window - PromptTokens);

        if (maximum <= 0)
        {
            var tooLarge = ((Reason?)Reason.ContextLimit, 0);

            return tooLarge;
        }

        int affordable = Affordable(usage, (int)Math.Min(available, maximum));

        Reason? stop = affordable == 0 ? Reason.CostLimit : null;

        var admission = (stop, affordable);

        return admission;
    }

    private int Affordable(Metrics usage, int maximum)
    {
        if (Limits.Cost is not decimal ceiling)
        {
            return maximum;
        }

        if (Provider.InputPerMillion is not decimal input || Provider.OutputPerMillion is not decimal output)
        {
            return 0;
        }

        if (input < 0 || output < 0)
        {
            return 0;
        }

        decimal remaining = ceiling - (usage.Cost ?? 0) - input * PromptTokens / 1_000_000;

        if (remaining < 0)
        {
            return 0;
        }

        if (output == 0 || remaining >= output * maximum / 1_000_000)
        {
            return maximum;
        }

        int count = (int)decimal.Floor(remaining * 1_000_000 / output);

        return count;
    }

    /// <summary>Records a conservative debit that survives a crash before settlement.</summary>
    public Metrics Reserve(Metrics previous, int output)
    {
        var reservation = Settle(previous, null, null, output, true);

        return reservation;
    }

    /// <summary>Substitutes the observed charge for the reservation using the same pre-attempt totals.</summary>
    public Metrics Settle(Metrics previous, int? prompt, int? generated, int estimatedOutput, bool interrupted)
    {
        int input = prompt ?? PromptTokens;

        int output = generated ?? estimatedOutput;

        ArgumentOutOfRangeException.ThrowIfNegative(input);

        ArgumentOutOfRangeException.ThrowIfNegative(output);

        bool estimated = prompt == null || generated == null;

        bool uncertain = estimated && interrupted;

        decimal? charge = (input * Provider.InputPerMillion + output * Provider.OutputPerMillion) / 1_000_000;

        var updated = previous with
        {
            InputTokens = checked(previous.InputTokens + input),
            OutputTokens = checked(previous.OutputTokens + output),
            ModelCalls = checked(previous.ModelCalls + 1),
            EstimatedAttempts = previous.EstimatedAttempts + (estimated ? 1 : 0),
            UncertainAttempts = previous.UncertainAttempts + (uncertain ? 1 : 0),
            Cost = (previous.Cost ?? 0) + charge
        };

        return updated;
    }

    /// <summary>Stops responses that exceeded an estimate before using their text or calls.</summary>
    public Reason? Overrun(Metrics usage, int? reportedOutput, int admittedOutput)
    {
        if (reportedOutput > admittedOutput)
        {
            return Reason.OutputLimit;
        }

        if ((long)usage.InputTokens + usage.OutputTokens > Limits.Tokens)
        {
            return Reason.TokenLimit;
        }

        if (usage.Cost > Limits.Cost)
        {
            return Reason.CostLimit;
        }

        return null;
    }
}
