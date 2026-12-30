using AgentHarness.Domain;

namespace AgentHarness.Ports.Outbound;

/// <summary>Provides host constraints and binds tool page sizes under the session lease.</summary>
public interface IRunBudget
{
    /// <summary>Gets the configured host constraints.</summary>
    Limits Defaults
    {
        get;
    }

    /// <summary>Applies the effective limits for a new or resumed session.</summary>
    void Bind(Limits limits);
}
