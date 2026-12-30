using AgentHarness.Composition;
using AgentHarness.Cli.Configuration;
using AgentHarness.Cli.Localization;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Cli.Hosting;

internal sealed class CliApplication(Dictionary<string, string> initialOptions, List<string> initialWords)
    : CliSettings(initialOptions, initialWords)
{
    public async Task<int> Run(CancellationToken token)
    {
        if (words.Count == 0 || Flag("help"))
        {
            Console.WriteLine(Options.Help);

            return 0;
        }

        var root = Path.GetFullPath(Get("workspace", Environment.CurrentDirectory));

        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException(root);
        }

        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var home = Path.GetFullPath(Get("state", Path.Combine(user, ".agentharness")));

        if (words[0] is "inspect" or "migrate")
        {
            await Inspect(home, token);

            return 0;
        }

        if (words[0] is "run" or "resume")
        {
            WorkspacePaths.RequireSeparate(root, home);
        }

        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false
        };

        using var http = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        if (words.SequenceEqual(["models", "list"]))
        {
            await ListModelsAsync(http, token);

            return 0;
        }

        var connection = await ResolveAsync(http, token);

        var profile = CreateProfile();

        var model = CreateModel(http, profile, connection);

        var limits = CreateLimits(profile);

        var skills = CreateSkills(root, home, user);

        int workspaceCode = await new CliWorkspace(options, words).RunWorkspace(root, home, skills, model, limits, token);

        return workspaceCode;
    }

    private async Task Inspect(string home, CancellationToken token)
    {
        var archive = new SessionArchive(home);

        SessionInspection summary;

        if (words[0] == "inspect")
        {
            summary = await archive.InspectAsync(words[1], token);
        }
        else
        {
            summary = await archive.CopyAsync(words[1], options["to"], token);
        }

        Print(summary);
    }

    ModelProfile CreateProfile()
    {
        var identifier = Get("model", "unselected");

        var profile = ProviderConnection.Defaults(Get("provider", ""), identifier);

        if (options.TryGetValue("model-profile", out var profileFile))
        {
            profile = System.Text.Json.JsonSerializer.Deserialize<ModelProfile>(File.ReadAllText(profileFile),
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new ArgumentException(CliText.Get("InvalidModelProfile"));
        }

        profile = profile with
        {
            Window = Number("window", profile.Window),
            Output = Number("output", profile.Output),
            ToolChars = Number("tool-chars", profile.ToolChars),
            CompactAt = Number("compact-at", profile.CompactAt),
            CompactTo = Number("compact-to", profile.CompactTo)
        };

        profile.Apply(new Limits());

        return profile;
    }

    private async Task ListModelsAsync(HttpClient client, CancellationToken token)
    {
        var connection = ResolveConnection();

        var models = await connection.ListAsync(client, token);

        Print(new
        {
            providers = ProviderConnection.Names,
            connection = connection.Name,
            models,
            selected = connection.SelectModel(models)
        });
    }

    private async Task<ProviderConnection?> ResolveAsync(HttpClient http, CancellationToken token)
    {
        bool inference = words[0] is "run" or "resume";

        if (!inference)
        {
            return null;
        }

        var connection = ResolveConnection();

        string identifier = Get("model", connection.Model);

        if (string.IsNullOrWhiteSpace(identifier))
        {
            var available = await connection.ListAsync(http, token);

            identifier = connection.SelectModel(available) ?? throw new ArgumentException("Select --model. Available models: " + string.Join(", ", available));
        }

        options["provider"] = connection.Provider;

        options["model"] = identifier;

        options["endpoint"] = connection.Endpoint;

        if (!options.ContainsKey("model-profile") && connection.Window != 32768)
        {
            options.TryAdd("window", connection.Window.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        options.TryAdd("think", connection.Think.ToString());

        return connection;
    }

    private ProviderConnection ResolveConnection()
    {
        var profile = new ProviderConnection(options.GetValueOrDefault("provider"), options.GetValueOrDefault("endpoint"));

        return profile;
    }

    IModelProvider? CreateModel(HttpClient http, ModelProfile profile, ProviderConnection? connection)
    {
        if (connection == null)
        {
            return null;
        }

        var identifier = options["model"];

        var caps = new Capabilities(identifier, !Flag("text-only"), !Flag("no-stream"),
            Price("input-price"), Price("output-price"), profile.Window);

        var model = connection.Connect(http, caps, Flag("think"));

        return model;
    }

    Limits CreateLimits(ModelProfile profile)
    {
        var limits = new Limits(Number("turns", 20), Number("actions", 32), Number("tokens", (int)Math.Min(int.MaxValue, Math.Max(60000L, profile.Window * 20L))),
            Price("cost"), Number("seconds", 300), Number("retries", 2), Number("repeats", 2), Number("context", profile.Window));

        limits = profile.Apply(limits) with
        {
            Context = Number("context", profile.Window)
        };

        return limits;
    }

    IReadOnlyList<string> CreateSkills(string root, string home, string user)
    {
        List<string> roots = [Path.Combine(AppContext.BaseDirectory, "skills")];

        roots.Add(Path.Combine(home, "skills"));

        roots.Add(Path.Combine(user, ".agents", "skills"));

        if (Flag("trust-project"))
        {
            roots.Add(WorkspacePaths.Inside(root, ".agents/skills"));
        }

        return roots;
    }
}
