using AgentHarness.Adapters.Models.Providers;
using System.Text.Json;
using AgentHarness.Cli.Localization;

namespace AgentHarness.Cli.Configuration;

static class Options
{
    public static string Help => CliText.Get("Help");

    static readonly HashSet<string> Flags = ["help", "json", "network", "no-filesystem", "text-only", "no-stream",
        "think", "trust-project", "git-push", "external-messaging", "no-commands", "review-files"];

    static readonly HashSet<string> Strings = ["config", "provider", "model", "endpoint", "workspace", "state",
        "access", "execution", "input-price", "output-price", "window", "turns", "actions", "tokens", "cost", "seconds",
        "retries", "context", "mcp", "model-profile", "output", "tool-chars", "compact-at", "compact-to"];

    static readonly HashSet<string> PermissionKeys = ["network", "git-push", "external-messaging", "no-filesystem"];

    static string Key(string name)
    {
        var key = name switch
        {
            "approvalMode" or "profile" or "mode" => "access",
            "filesystem" => "no-filesystem",
            "gitPush" => "git-push",
            "externalMessaging" => "external-messaging",
            "maxTurns" => "turns",
            "maxRuntimeSeconds" => "seconds",
            "maxRetries" => "retries",
            "maxCostUsd" => "cost",
            _ => name
        };

        return key;
    }

    static string Value(string name, string value)
    {
        if (Key(name) == "access" && name != "access" && value.Equals("FullAccess", StringComparison.OrdinalIgnoreCase))
        {
            return "LegacyFullAccess";
        }

        if (name == "filesystem")
        {
            string filesystemValue = value.ToLowerInvariant() switch
            {
                "workspace" => "false",
                "deny" => "true",
                _ => throw new ArgumentException(CliText.Get("ExpectedWorkspace"))
            };

            return filesystemValue;
        }

        if (Key(name) == "execution" && value.Equals("sandbox", StringComparison.OrdinalIgnoreCase))
        {
            return "Docker";
        }

        if (Flags.Contains(Key(name)))
        {
            string flagValue = value.ToLowerInvariant() switch
            {
                "true" or "allow" => "true",
                "false" or "deny" => "false",
                _ => throw new ArgumentException(CliText.Format("InvalidSetting", name))
            };

            return flagValue;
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

        ValidateCommand(words);

        MergeConfig(options);

        if (options.TryGetValue("provider", out var kind) && !ProviderCatalog.Presets.Any(p => p.Provider == kind))
        {
            throw new ArgumentException("Unknown provider. Run models list to see provider IDs.");
        }

        ValidateNumbers(options);

        var parsed = (options, words);

        return parsed;
    }

    static void ParseOption(string[] args, ref int index, Dictionary<string, string> options)
    {
        var name = args[index][2..];

        var key = Key(name);

        bool hasValue = index + 1 < args.Length && !args[index + 1].StartsWith("--");

        if (Flags.Contains(key))
        {
            ParseFlag(args, ref index, options, name, key, hasValue);

            return;
        }

        if (Strings.Contains(key) && hasValue)
        {
            options.Add(key, Value(name, args[++index]));

            return;
        }

        throw new ArgumentException(CliText.Format("UnknownOption", key));
    }

    static void ParseFlag(string[] args, ref int index, Dictionary<string, string> options,
        string name, string key, bool hasValue)
    {
        bool explicitValue = hasValue && IsFlagValue(args[index + 1]);

        bool permission = PermissionKeys.Contains(key);

        if (!explicitValue && hasValue && permission)
        {
            throw new ArgumentException(CliText.Format("InvalidPermission", name));
        }

        if (!explicitValue && name != key)
        {
            throw new ArgumentException(CliText.Format("MissingValue", name));
        }

        string value = "true";

        if (explicitValue)
        {
            value = Value(name, args[++index]);
        }

        options.Add(key, value);
    }

    static bool IsFlagValue(string value)
    {
        bool named = value.ToLowerInvariant() is "allow" or "deny" or "workspace";

        bool valid = named || bool.TryParse(value, out _);

        return valid;
    }

    static void ValidateCommand(List<string> words)
    {
        if (words.FirstOrDefault() == "command")
        {
            throw new ArgumentException("Managed commands were retired. Use run_command with --access Project or FullAccess.");
        }

        if (words.FirstOrDefault() == "eval")
        {
            throw new ArgumentException("Use agentharness-eval for evaluation commands.");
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

            var normalized = Key(property.Name);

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
