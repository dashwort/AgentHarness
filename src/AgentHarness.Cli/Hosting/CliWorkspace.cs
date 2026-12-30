using AgentHarness.Ports.Inbound;
using AgentHarness.Composition;
using AgentHarness.Protocol;
using AgentHarness.Cli.Configuration;
using AgentHarness.Cli.Localization;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Cli.Hosting;

internal sealed class CliWorkspace(Dictionary<string, string> initialOptions, List<string> initialWords)
    : CliSettings(initialOptions, initialWords)
{
    public async Task<int> RunWorkspace(string root, string home, IReadOnlyList<string> roots, IModelProvider? model,
        Limits limits, CancellationToken token)
    {
        var settings = CreatePermissions();

        var runtime = new RuntimeOptions(root, home, settings, limits, roots)
        {
            Confirm = Confirmation(),
            McpProgram = options.GetValueOrDefault("mcp")
        };

        var factory = new RuntimeFactory(runtime);

        if (IsList("skills"))
        {
            Print(factory.Skills);

            return 0;
        }

        if (IsList("tools"))
        {
            Print(await factory.ListToolsAsync(token));

            return 0;
        }

        string id = Get("id", Guid.NewGuid().ToString("N"));

        if (words[0] == "resume")
        {
            id = words[1];
        }

        ArgumentNullException.ThrowIfNull(model);

        await using var session = await factory.ComposeAsync(id, model, token);

        var runner = session.Runner;

        var result = await RunAgent(runner, id, limits, token);

        WriteResult(id, result);

        int code = ExitCode(result);

        return code;
    }

    private static int ExitCode(State result)
    {
        int code = result.Stop switch
        {
            Reason.Completed when result.Outcome is TaskOutcome.Answered or TaskOutcome.Verified or TaskOutcome.Unverified => 0,
            Reason.Cancelled => 130,
            Reason.AmbiguousAction => 3,
            _ => 1
        };

        return code;
    }

    internal Permissions CreatePermissions()
    {
        string mode = Get("access", "ReadOnly");

        if (!Enum.GetNames<Profile>().Contains(mode, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Choose ReadOnly, Project or FullAccess.");
        }

        var profile = Enum.Parse<Profile>(mode, true);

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

    bool IsList(string kind)
    {
        bool matches = words.Count == 2 && words[0] == kind && words[1] == "list";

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

            Console.Error.WriteLine(CommandPreview.Describe(call));

            string expected = RunOnceAnswer(call);

            Console.Error.Write($"Type {expected} to run once. Enter anything else to deny. ");

            bool run = string.Equals(await Console.In.ReadLineAsync(token), expected, StringComparison.OrdinalIgnoreCase);

            return run;
        }

        Console.Error.Write($"Allow {Wire.Encode(call)}? [y/N] ");

        bool approved = string.Equals(await Console.In.ReadLineAsync(token), "y", StringComparison.OrdinalIgnoreCase);

        return approved;
    }

    async Task<State> RunAgent(IAgentRunner runner, string id, Limits limits, CancellationToken token)
    {
        if (words[0] == "run" && words.Count >= 2)
        {
            var request = new Request(id, string.Join(" ", words.Skip(1)), limits);

            if (options.TryGetValue("check", out var command))
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(command);

                request = request with
                {
                    Requirements = [new(command)]
                };
            }

            var result = await runner.RunAsync(request, token);

            return result;
        }

        if (words[0] == "resume")
        {
            if (options.Keys.Any(key => key.StartsWith("add-") || key == "recover"))
            {
                var recovered = await runner.RecoverAsync(id, Recovery(), token);

                return recovered;
            }

            var result = await runner.ResumeAsync(id, token);

            return result;
        }

        throw new ArgumentException(CliText.Get("ExpectedRunCommand"));
    }

    private RecoveryDecision Recovery()
    {
        var name = Get("recover", "Extend");

        if (!Enum.GetNames<RecoveryAction>().Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Choose Extend, Retry, Reconcile, Repair, Unblock or Abandon.");
        }

        var action = Enum.Parse<RecoveryAction>(name, true);

        var decision = new RecoveryDecision(action, Get("explanation", ""), Number("add-turns", 0),
            Number("add-actions", 0), Number("add-tokens", 0), Price("add-cost") ?? 0)
        {
            ExpectedRevision = long.Parse(options["revision"]),
            DecisionId = options["decision"],
            OperationId = options.GetValueOrDefault("operation")
        };

        return decision;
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
                result.Outcome,
                result.Revision,
                result.PendingOperation,
                result.AllowedRecovery,
                result.RequiresWorkspaceReview,
                result.CanResume,
                outstanding = CompletionEvaluator.Outstanding(result),
                result.Answer,
                result.Metrics,
                guidance
            });

            return;
        }

        Console.WriteLine(result.Answer);

        Console.Error.WriteLine($"{id} {result.Stop} {result.Outcome} revision={result.Revision} operation={result.PendingOperation?.Id}");

        foreach (var check in CompletionEvaluator.Outstanding(result))
        {
            Console.Error.WriteLine($"Outstanding check: {check.Command}");
        }

        if (guidance != null)
        {
            Console.Error.WriteLine(guidance);
        }
    }
}
