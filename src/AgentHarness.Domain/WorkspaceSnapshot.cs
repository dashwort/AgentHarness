namespace AgentHarness.Domain;

/// <summary>Content digest of scoped project inputs at a single observation.</summary>
public sealed record WorkspaceSnapshot(string Scope, string Digest, DateTimeOffset ObservedAt)
{
    /// <summary>Version of the file selection and hashing algorithm.</summary>
    public const string CurrentScope = "project-v1";

    /// <summary>Compares scoped contents while ignoring when each observation was made.</summary>
    public bool Matches(WorkspaceSnapshot? other)
    {
        bool valid = Scope == CurrentScope && Digest is { Length: 64 } && Digest.All(char.IsAsciiHexDigit);

        bool same = valid && other?.Scope == Scope && other.Digest == Digest;

        return same;
    }
}
