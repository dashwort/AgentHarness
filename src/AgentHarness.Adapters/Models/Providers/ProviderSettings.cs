using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentHarness.Adapters.Models.Providers;

/// <summary>Round trips per-user settings with optimistic conflict detection.</summary>
public sealed class ProviderSettings(string folder)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private string? _snapshot;

    /// <summary>Gets the standard per-user directory shared by Studio and the CLI.</summary>
    public static string UserFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AgentHarness", "Studio");

    /// <summary>Gets the user editable file.</summary>
    public string FilePath { get; } = Path.Combine(folder, "appsettings.json");

    /// <summary>Gets the last successfully loaded settings.</summary>
    public ProviderDocument Current
    {
        get; private set;
    } = new();

    /// <summary>Reads the file while preserving the previous settings on validation errors.</summary>
    public ProviderDocument Load()
    {
        var raw = Read();

        ProviderDocument next = new();

        if (raw != null)
        {
            next = Parse(raw);
        }

        next.Validate();

        _snapshot = raw;

        Current = next;

        return next;
    }

    private static ProviderDocument Parse(string raw)
    {
        var data = JsonSerializer.Deserialize<ProviderDocument>(raw, Json) ?? throw new JsonException("Expected a settings object.");

        return data;
    }

    private string? Read()
    {
        if (File.Exists(FilePath))
        {
            var raw = File.ReadAllText(FilePath);

            return raw;
        }

        return null;
    }

    /// <summary>Replaces one named profile while preserving the others.</summary>
    public void Save(ProviderProfile profile, bool makeDefault = true)
    {
        var profiles = Current.Providers.ToList();

        int index = profiles.FindIndex(p => p.Name == profile.Name);

        if (index < 0)
        {
            profiles.Add(profile);
        }
        else
        {
            profiles[index] = profile;
        }

        var next = Current with
        {
            Providers = [.. profiles],
            DefaultProvider = makeDefault ? profile.Name : Current.DefaultProvider
        };

        next.Validate();

        Directory.CreateDirectory(folder);

        using var guard = File.Open(FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);

        var raw = JsonSerializer.Serialize(next, Json);

        var temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            File.WriteAllText(temp, raw);

            if (Read() != _snapshot)
            {
                throw new IOException("Settings changed on disk. Reload before saving.");
            }

            File.Move(temp, FilePath, true);

            Current = next;

            _snapshot = raw;
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
