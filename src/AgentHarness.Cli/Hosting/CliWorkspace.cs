using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Models;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Cli.Configuration;
using AgentHarness.Cli.Localization;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Cli.Hosting;

internal sealed class CliWorkspace(Dictionary<string, string> initialOptions, List<string> initialWords)
    : CliSettings(initialOptions, initialWords)
{
    public async Task<int> RunWorkspace(string root, string home, Skills skills, IModelProvider? model,
        Limits limits, CancellationToken token)
    {
        var settings = CreatePermissions();

        var policy = new Policy(root, settings, Confirmation(), skills.Roots);

        if (PrintCatalog(skills))
        {
            return 0;
        }

        string id = Get("id", Guid.NewGuid().ToString("N"));

        if (words[0] == "resume")
        {
            id = words[1];
        }

        var sessions = new Sessions(Path.Combine(home, "sessions"));

        var hosts = await DiscoverHosts(root, policy, token);

        string? folder = null;

        if (words[0] != "tools")
        {
            folder = sessions.Folder(id);
        }

        var tools = new Toolbox(root, skills, policy, hosts, folder, limits.ReadPageSize());

        var extensions = new SessionExtensions(folder ?? Path.Combine(home, "sessions", "catalog"));

        var taskTools = new TaskTools(tools, policy, extensions);

        if (IsList("tools"))
        {
            Print(taskTools.Tools);

            return 0;
        }

        ArgumentNullException.ThrowIfNull(model);

        var context = new WorkspaceContext(root, new TaskContext(new ContextManager(), extensions, taskTools));

        var runner = new AgentRunner(model, taskTools, taskTools, taskTools, sessions, context, sessions, extensions);

        var result = await RunAgent(runner, id, limits, token);

        WriteResult(id, result);

        int code = ExitCode(result);

        return code;
    }

    private static int ExitCode(State result)
    {
        int code = result.Stop switch
        {
            Reason.Completed => 0,
            Reason.Cancelled => 130,
            Reason.AmbiguousAction => 3,
            _ => 1
        };

        return code;
    }

    internal Permissions CreatePermissions()
    {
        string mode = Get("access", "ReadOnly");

        bool legacyFull = mode == "LegacyFullAccess";

        if (legacyFull)
        {
            bool trusted = Get("execution", "Disabled").Equals("Trusted", StringComparison.OrdinalIgnoreCase);

            bool granted = LegacyHostGranted();

            if (!trusted || !granted)
            {
                throw new ArgumentException("Legacy full access cannot be preserved. Select --access Project or explicitly select --access FullAccess.");
            }

            mode = "FullAccess";
        }

        if (IsLegacyMode(mode))
        {
            if (!CanMigrateExecution())
            {
                throw new ArgumentException("Legacy execution was retired. Select --access Project to request host commands.");
            }

            bool review = IsReviewMode(mode);

            var migrated = new Permissions(Profile.Project, !Flag("no-filesystem"), CommandsEnabled: false,
                ReviewFiles: review || Flag("review-files"));

            return migrated;
        }

        if (!Enum.TryParse<Profile>(mode, true, out var profile) || !Enum.IsDefined(profile) || int.TryParse(mode, out _))
        {
            throw new ArgumentException("Choose ReadOnly, Project or FullAccess.");
        }

        if (!legacyFull && options.ContainsKey("execution"))
        {
            throw new ArgumentException("The execution option was retired. Select an access level.");
        }

        if (profile == Profile.FullAccess && Flag("no-filesystem"))
        {
            throw new ArgumentException("Full access requires explicit host access.");
        }

        var settings = CurrentPermissions(profile);

        return settings;
    }

    private Permissions CurrentPermissions(Profile profile)
    {
        bool commands = !Flag("no-commands");

        bool review = Flag("review-files");

        bool restricted = !commands || review;

        if (profile != Profile.Project && restricted)
        {
            throw new ArgumentException("Command and file review restrictions require --access Project.");
        }

        var settings = new Permissions(profile, !Flag("no-filesystem"), commands, review);

        return settings;
    }

    private bool LegacyHostGranted()
    {
        bool tools = Flag("network") && Flag("git-push") && Flag("external-messaging");

        bool granted = tools && !Flag("no-filesystem");

        return granted;
    }

    private static bool IsLegacyMode(string mode)
    {
        bool legacy = new[] { "Ask", "Workspace", "Unattended", "Interactive" }.Contains(mode, StringComparer.OrdinalIgnoreCase);

        return legacy;
    }

    private bool CanMigrateExecution()
    {
        string execution = Get("execution", "Disabled");

        bool supported = execution.Equals("Disabled", StringComparison.OrdinalIgnoreCase) ||
            execution.Equals("Managed", StringComparison.OrdinalIgnoreCase);

        return supported;
    }

    private static bool IsReviewMode(string mode)
    {
        bool review = mode.Equals("Ask", StringComparison.OrdinalIgnoreCase) ||
            mode.Equals("Interactive", StringComparison.OrdinalIgnoreCase);

        return review;
    }

    bool PrintCatalog(Skills skills)
    {
        if (IsList("skills"))
        {
            Print(((ISkillCatalog)skills).Skills);

            return true;
        }

        return false;
    }

    bool IsList(string kind)
    {
        bool matches = words[0] == kind && words[1] == "list";

        return matches;
    }

    private static Func<Call, CancellationToken, ValueTask<bool>>? Confirmation()
    {
        if (CanPrompt())
        {
            return Confirm;
        }

        return null;
    }

    private static bool CanPrompt()
    {
        bool available = !Console.IsInputRedirected && !Console.IsErrorRedirected;

        return available;
    }

    internal static string RunOnceAnswer(Call call)
    {
        string answer = "run " + call.Require("invocation")[..8];

        return answer;
    }

    static async ValueTask<bool> Confirm(Call call, CancellationToken token)
    {
        if (call.Name == BuiltinToolNames.RunCommand)
        {
            if (!CanPrompt())
            {
                return false;
            }

            Console.Error.WriteLine(HostCommand.Preview(call));

            string expected = RunOnceAnswer(call);

            Console.Error.Write($"Type {expected} to run once. Enter anything else to deny. ");

            bool run = string.Equals(await Console.In.ReadLineAsync(token), expected, StringComparison.OrdinalIgnoreCase);

            return run;
        }

        Console.Error.Write($"Allow {Wire.Encode(call)}? [y/N] ");

        bool approved = string.Equals(await Console.In.ReadLineAsync(token), "y", StringComparison.OrdinalIgnoreCase);

        return approved;
    }

    async Task<IReadOnlyList<HostTool>> DiscoverHosts(string root, Policy policy, CancellationToken token)
    {
        if (!options.TryGetValue("mcp", out var program))
        {
            IReadOnlyList<HostTool> discoverHostsResult = [];

            return discoverHostsResult;
        }

        var hosts = await new LocalMcp(root, policy, program, []).DiscoverAsync(token);

        return hosts;
    }

    async Task<State> RunAgent(AgentRunner runner, string id, Limits limits, CancellationToken token)
    {
        if (words[0] == "run" && words.Count >= 2)
        {
            var request = new Request(id, string.Join(" ", words.Skip(1)), limits) { RequirePlan = true };

            var result = await runner.RunAsync(request, token);

            return result;
        }

        if (words[0] == "resume")
        {
            var result = await runner.ResumeAsync(id, token);

            return result;
        }

        throw new ArgumentException(CliText.Get("ExpectedRunCommand"));
    }

    void WriteResult(string id, State result)
    {
        string? guidance = null;

        if (result.Stop == Reason.ConfigurationChanged)
        {
            guidance = "Permissions or model changed. Start a new session.";
        }

        if (Flag("json"))
        {
            Print(new
            {
                id,
                result.Stop,
                result.Answer,
                result.Metrics,
                guidance
            });

            return;
        }

        Console.WriteLine(result.Answer);

        Console.Error.WriteLine($"{id} {result.Stop}");

        if (guidance != null)
        {
            Console.Error.WriteLine(guidance);
        }
    }
}
