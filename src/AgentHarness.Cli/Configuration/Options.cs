using AgentHarness.Composition;
using System.Text.Json;
using AgentHarness.Cli.Localization;

namespace AgentHarness.Cli.Configuration;

static class Options
{
    public static string Help => CliText.Get("Help");

    static readonly HashSet<string> Flags = ["help", "json", "no-filesystem", "text-only", "no-stream",
        "think", "trust-project", "no-commands", "review-files"];

    static readonly HashSet<string> Strings = ["config", "provider", "model", "endpoint", "workspace", "state",
        "revision", "operation", "decision", "to", "access", "id", "check", "recover", "explanation", "add-turns", "add-actions", "add-tokens", "add-cost", "input-price", "output-price", "window", "turns", "actions", "tokens", "cost", "seconds",
        "retries", "context", "mcp", "model-profile", "output", "tool-chars", "compact-at", "compact-to"];

    static string Value(string name, string value)
    {
        if (Flags.Contains(name))
        {
            if (!bool.TryParse(value, out bool flag))
            {
                throw new ArgumentException(CliText.Format("InvalidSetting", name));
            }

            string normalized = flag.ToString().ToLowerInvariant();

            return normalized;
        }

        return value;
    }

    public static (Dictionary<string, string>, List<string>) Parse(string[] args)
    {
        var options = new Dictionary<string, string>();

        var words = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--"))
            {
                words.Add(args[i]);

                continue;
            }

            ParseOption(args, ref i, options);
        }

        MergeConfig(options);

        ValidateCommand(words, options);

        if (options.TryGetValue("provider", out var kind) && !ProviderConnection.Names.Contains(kind))
        {
            throw new ArgumentException("Unknown provider. Run models list to see provider IDs.");
        }

        if (options.ContainsKey("id") && words.FirstOrDefault() != "run")
        {
            throw new ArgumentException("Use --id only for a new run. Resume takes a positional session ID.");
        }

        if (options.ContainsKey("check") && words.FirstOrDefault() != "run")
        {
            throw new ArgumentException("A check must be declared when starting a run.");
        }

        ValidateRecovery(words.FirstOrDefault(), options);

        ValidateNumbers(options);

        var parsed = (options, words);

        return parsed;
    }

    private static void ValidateRecovery(string? command, Dictionary<string, string> options)
    {
        if (options.ContainsKey("to") != (command == "migrate"))
        {
            throw new ArgumentException("Use migrate SESSION --to NEW_SESSION.");
        }

        bool recovery = options.Keys.Any(key => key.StartsWith("add-") || key == "recover");

        bool bound = options.Keys.Any(key => key is "revision" or "operation" or "decision");

        bool invalid = recovery && command != "resume";

        if (recovery != bound || invalid)
        {
            throw new ArgumentException("Recovery requires resume with --revision and --decision.");
        }

        if (!recovery)
        {
            return;
        }

        bool revision = long.TryParse(options.GetValueOrDefault("revision"), out var number) && number >= 0;

        if (!revision || string.IsNullOrWhiteSpace(options.GetValueOrDefault("decision")))
        {
            throw new ArgumentException("Specify the inspected --revision and a unique --decision.");
        }
    }

    static void ParseOption(string[] args, ref int index, Dictionary<string, string> options)
    {
        var key = args[index][2..];

        bool hasValue = index + 1 < args.Length && !args[index + 1].StartsWith("--");

        if (Flags.Contains(key))
        {
            ParseFlag(args, ref index, options, key, hasValue);

            return;
        }

        if (Strings.Contains(key) && hasValue)
        {
            options.Add(key, Value(key, args[++index]));

            return;
        }

        throw new ArgumentException(CliText.Format("UnknownOption", key));
    }

    static void ParseFlag(string[] args, ref int index, Dictionary<string, string> options,
        string key, bool hasValue)
    {
        bool explicitValue = hasValue && bool.TryParse(args[index + 1], out _);

        string value = "true";

        if (explicitValue)
        {
            value = Value(key, args[++index]);
        }

        options.Add(key, value);
    }

    static void ValidateCommand(List<string> words, Dictionary<string, string> options)
    {
        if (options.GetValueOrDefault("help") == "true")
        {
            return;
        }

        if (options.ContainsKey("explanation") && !options.ContainsKey("recover"))
        {
            throw new ArgumentException("An explanation requires an explicit recovery decision.");
        }

        if (words.FirstOrDefault() == "command")
        {
            throw new ArgumentException("Managed commands were retired. Use run_command with --access Project or FullAccess.");
        }

        if (words.FirstOrDefault() == "eval")
        {
            throw new ArgumentException("Use agentharness-eval for evaluation commands.");
        }

        bool valid = words switch
        {
            [] => true,
            ["run", _, ..] => true,
            ["resume" or "inspect" or "migrate", _] => true,
            ["models" or "tools" or "skills", "list"] => true,
            _ => false
        };

        if (!valid)
        {
            throw new ArgumentException(CliText.Get("ExpectedRunCommand"));
        }
    }

    static void MergeConfig(Dictionary<string, string> options)
    {
        if (!options.TryGetValue("config", out var path))
        {
            return;
        }

        using var file = JsonDocument.Parse(File.ReadAllText(path));

        MergeElement(file.RootElement, options);
    }

    static void MergeElement(JsonElement element, Dictionary<string, string> options)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name is "permissions" or "limits")
            {
                MergeElement(property.Value, options);

                continue;
            }

            var normalized = property.Name;

            if (!Flags.Contains(normalized) && !Strings.Contains(normalized))
            {
                throw new ArgumentException(CliText.Format("UnknownConfig", property.Name));
            }

            options.TryAdd(normalized, Value(property.Name, property.Value.ToString()));
        }
    }

    static void ValidateNumbers(Dictionary<string, string> options)
    {
        foreach (var key in new[] { "input-price", "output-price", "cost" })
        {
            if (!options.TryGetValue(key, out var price))
            {
                continue;
            }

            bool valid = decimal.TryParse(price, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var amount);

            if (!valid || amount < 0)
            {
                throw new ArgumentException(CliText.Format("NonnegativeAmount", key));
            }
        }
    }
}
