using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;
using System.Text.Json;

namespace AgentHarness.Protocol;

/// <summary>Uses the shared JSON representation for model inputs and tool calls.</summary>
public sealed class JsonModelProtocol : IModelProtocol
{
    /// <inheritdoc/>
    public string Encode<T>(T value)
    {
        var encoded = Wire.Encode(value);

        return encoded;
    }

    /// <inheritdoc/>
    public Call? ParseCall(string text)
    {
        var call = Wire.ParseCall(text);

        return call;
    }

    /// <inheritdoc/>
    public bool Valid(Call call)
    {
        bool valid = call.Valid();

        return valid;
    }

    /// <inheritdoc/>
    public string? Get(Call call, string name)
    {
        var value = call.Get(name);

        return value;
    }

    /// <inheritdoc/>
    public string[] ReadList(Call call, string name)
    {
        using var json = JsonDocument.Parse(call.Arguments);

        var values = json.RootElement.GetProperty(name).EnumerateArray().Select(x => x.GetString() ?? "").ToArray();

        return values;
    }
}
