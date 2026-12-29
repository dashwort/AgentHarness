using AgentHarness.Domain;

namespace AgentHarness.Adapters.Models;

/// <summary>Looks up bundled text model limits by provider and model ID.</summary>
public static class ModelCatalog
{
    private static readonly Dictionary<string, (int Window, int Output)> Entries = Load();

    /// <summary>Resolves a model, using a conservative default for unknown IDs.</summary>
    public static ModelProfile Resolve(string provider, string model)
    {
        string id = model.ToLowerInvariant();

        string key = provider.ToLowerInvariant() + "/" + id;

        if (!Entries.TryGetValue(key, out var limits) && !Entries.TryGetValue(id, out limits))
        {
            string normalized = id.Replace(":latest", "").Replace(':', '-');

            if (!Entries.TryGetValue(normalized, out limits))
            {
                var fallback = new ModelProfile();

                return fallback;
            }
        }

        var profile = new ModelProfile(limits.Window, Math.Min(limits.Output, 16384),
            Math.Clamp(limits.Window / 4, 1800, 64000));

        return profile;
    }

    private static Dictionary<string, (int, int)> Load()
    {
        using var stream = typeof(ModelCatalog).Assembly.GetManifestResourceStream("AgentHarness.Adapters.Models.tsv")!;

        using var reader = new StreamReader(stream);

        var entries = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);

        var aliases = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);

        while (reader.ReadLine() is string line)
        {
            var fields = line.Split('\t');

            var value = (int.Parse(fields[1]), int.Parse(fields[2]));

            entries[fields[0]] = value;

            int slash = fields[0].IndexOf('/');

            string alias = fields[0][(slash + 1)..];

            if (!aliases.TryGetValue(alias, out var old) || value.Item1 < old.Item1)
            {
                aliases[alias] = value;
            }
        }

        foreach (var entry in aliases)
        {
            entries.TryAdd(entry.Key, entry.Value);
        }

        return entries;
    }
}
