namespace AgentHarness.Adapters.Security;

/// <summary>Runtime access and optional restrictions.</summary>
public record Permissions(Profile Mode = Profile.ReadOnly, bool Filesystem = true,
    bool CommandsEnabled = true, bool ReviewFiles = false);
