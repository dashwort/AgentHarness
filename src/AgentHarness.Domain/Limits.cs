namespace AgentHarness.Domain;

/// <summary>The resource limits for an agent session.</summary>
public record Limits(int Turns = 20, int Actions = 32, int Tokens = 60_000,
    decimal? Cost = null, int Seconds = 300, int Retries = 2, int Repeats = 2, int Context = 8192,
    int Output = Limits.DefaultOutput, int ToolChars = 1800, int CompactAt = 85, int CompactTo = 65)
{
    /// <summary>Default generation ceiling for one provider call.</summary>
    public const int DefaultOutput = 4096;

    /// <summary>Applies request constraints without relaxing a host limit.</summary>
    public Limits Tighten(Limits? requested)
    {
        if (requested == null)
        {
            return this;
        }

        var cap = requested.Cost ?? Cost;

        if (Cost < cap)
        {
            cap = Cost;
        }

        var result = new Limits(
            Math.Min(Turns, requested.Turns),
            Math.Min(Actions, requested.Actions),
            Math.Min(Tokens, requested.Tokens),
            cap,
            Math.Min(Seconds, requested.Seconds),
            Math.Min(Retries, requested.Retries),
            Math.Min(Repeats, requested.Repeats),
            Math.Min(Context, requested.Context),
            Math.Min(Output, requested.Output),
            Math.Min(ToolChars, requested.ToolChars),
            Math.Min(CompactAt, requested.CompactAt),
            Math.Min(CompactTo, requested.CompactTo));

        return result;
    }

    /// <summary>Reapplies tightened host ceilings without undoing operator extensions on unchanged limits.</summary>
    public Limits OnResume(Limits? originalHost, Limits saved)
    {
        var bounded = Tighten(saved);

        if (originalHost == null)
        {
            return bounded;
        }

        bool lowerCost = originalHost.Cost == null || Cost < originalHost.Cost;

        var restored = bounded with
        {
            Turns = Turns < originalHost.Turns ? bounded.Turns : saved.Turns,
            Actions = Actions < originalHost.Actions ? bounded.Actions : saved.Actions,
            Tokens = Tokens < originalHost.Tokens ? bounded.Tokens : saved.Tokens,
            Cost = lowerCost ? bounded.Cost : saved.Cost
        };

        return restored;
    }

    /// <summary>Reserves space for a continuation marker within the runner's tool output cap.</summary>
    public int ReadPageSize()
    {
        int size = Math.Min(ToolChars, Math.Max(2, Context / 2 - 100));

        return size;
    }
}
