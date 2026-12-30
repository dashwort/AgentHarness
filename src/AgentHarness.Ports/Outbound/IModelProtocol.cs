using AgentHarness.Domain;

namespace AgentHarness.Ports.Outbound;

/// <summary>Translates between model messages and tool arguments.</summary>
public interface IModelProtocol
{
    /// <summary>Formats a value for inclusion in context or an execution record.</summary>
    string Encode<T>(T value);

    /// <summary>Creates a stable comparison key independent of provider identity or object property order.</summary>
    string ActionKey(Call call);

    /// <summary>Recognizes a tool request from a text-only response.</summary>
    Call? ParseCall(string text);

    /// <summary>Checks the argument shape before dispatch.</summary>
    bool Valid(Call call);

    /// <summary>Reads a named scalar argument when present.</summary>
    string? Get(Call call, string name);

    /// <summary>Reads a required list of text arguments.</summary>
    string[] ReadList(Call call, string name);
}
