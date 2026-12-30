using AgentHarness.Protocol;
using AgentHarness.Adapters.Tools;
using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Adapters.Security;

/// <summary>Enforces local tool permissions.</summary>
public sealed class Policy : IPermissionPolicy
{
    private readonly string _root;
    private readonly string[] _protected;
    private readonly Func<Call, CancellationToken, ValueTask<bool>>? _confirm;

    /// <summary>Creates a policy for a workspace.</summary>
    public Policy(string root, Permissions settings, Func<Call, CancellationToken, ValueTask<bool>>? confirm = null,
        IEnumerable<string>? protectedRoots = null, string? executablePath = null)
    {
        if (!Enum.IsDefined(settings.Mode))
        {
            throw new ArgumentException("Unknown permission profile.");
        }

        bool restricted = !settings.Filesystem || !settings.CommandsEnabled || settings.ReviewFiles;

        if (settings.Mode == Profile.FullAccess && restricted)
        {
            throw new ArgumentException("Full access requires unrestricted host access.", nameof(settings));
        }

        _root = Path.GetFullPath(root);

        _protected = [.. Paths.InstallationRoots(), .. (protectedRoots ?? []).Select(Paths.CanonicalRoot)];

        Settings = settings;

        _confirm = confirm;

        Runners = new RunnerPaths(Trusted || CanReviewCommand, executablePath);
    }

    internal RunnerPaths Runners
    {
        get;
    }

    /// <summary>Gets configured permissions.</summary>
    public Permissions Settings
    {
        get;
    }

    /// <summary>Describes effective permissions and workspace.</summary>
    public string Summary => Wire.Encode(Settings) + " root=" + _root + " runners=" + Runners.Identity +
        " protected=" + string.Join("|", _protected.Order(StringComparer.Ordinal));

    /// <summary>Gets whether host execution is explicitly trusted.</summary>
    public bool Trusted => Settings.Mode == Profile.FullAccess;

    internal bool CanReviewCommand => Settings.Mode == Profile.Project && CanRequest && _confirm != null;

    private bool CanRequest => Settings.Filesystem && Settings.CommandsEnabled;

    internal bool MatchesFolder(string folder)
    {
        bool matches = Path.TrimEndingDirectorySeparator(_root) == Path.TrimEndingDirectorySeparator(folder);

        return matches;
    }

    internal bool Offers(string name)
    {
        bool offered = Toolbox.AccessFor(name) switch
        {
            ToolAccess.Read or ToolAccess.Skill => Settings.Filesystem,
            ToolAccess.Write => Writable,
            ToolAccess.Command => CanRunCommand,
            ToolAccess.Utility => true,
            _ => false
        };

        return offered;
    }

    private bool HasCommandAccess => Trusted || CanReviewCommand;

    private bool CanRunCommand => HasCommandAccess && Runners.Shell != null;

    private bool Writable => CanWrite && CanReviewFiles;

    private bool CanWrite => Settings.Filesystem && Settings.Mode != Profile.ReadOnly;

    private bool CanReviewFiles => !Settings.ReviewFiles || _confirm != null;

    /// <summary>Checks permissions and requests file review when configured.</summary>
    public async ValueTask<bool> AllowAsync(Call call, CancellationToken token)
    {
        var decision = await DecideAsync(call, token);

        return decision.Allowed;
    }

    internal async ValueTask<(bool Allowed, bool Refused)> DecideAsync(Call call, CancellationToken token)
    {
        var denied = (false, false);

        var allowed = (true, false);

        token.ThrowIfCancellationRequested();

        if (!Offers(call.Name))
        {
            return denied;
        }

        if (Toolbox.AccessFor(call.Name) is not (ToolAccess.Read or ToolAccess.Write))
        {
            return allowed;
        }

        if (!ValidFile(call))
        {
            return denied;
        }

        bool writing = IsWrite(call.Name);

        if (writing && Settings.ReviewFiles)
        {
            var confirmed = await ConfirmAsync(call, token);

            var review = (confirmed, !confirmed);

            return review;
        }

        return allowed;
    }

    internal bool ValidFile(Call call)
    {
        try
        {
            string target = Paths.Inside(_root, call.Get("path") ?? ".");

            bool writing = IsWrite(call.Name);

            if (writing && _protected.Any(root => Paths.Contains(root, target)))
            {
                return false;
            }
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }

        return true;
    }

    /// <summary>Requests interactive confirmation.</summary>
    public async ValueTask<bool> ConfirmAsync(Call call, CancellationToken token)
    {
        if (_confirm == null)
        {
            return false;
        }

        var confirmed = await _confirm(call, token);

        return confirmed;
    }

    private static bool IsWrite(string name)
    {
        bool writing = Toolbox.AccessFor(name) == ToolAccess.Write;

        return writing;
    }

}
