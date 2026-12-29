using AgentHarness.Protocol;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

sealed class GroupedReadTools : IToolSet
{
    public List<string> Paths { get; } = [];

    public bool Changing
    {
        get; init;
    }

    public string? DeniedPath
    {
        get; init;
    }

    public string Summary => "test";

    public IReadOnlyList<Tool> Tools => [new(BuiltinToolNames.ReadFile, "read", Initial: true), new(BuiltinToolNames.WriteFile, "write", Initial: true)];

    public ValueTask<Output> ExecuteAsync(Call call, CancellationToken token)
    {
        if (call.Get("path") == DeniedPath)
        {
            var denied = ValueTask.FromResult(new Output("Denied by permission policy.", true, Denied: true));

            return denied;
        }

        Paths.Add(call.Require("path"));

        string contents = "contents";

        if (Changing)
        {
            contents = Paths.Count.ToString();
        }

        var result = ValueTask.FromResult(new Output(contents));

        return result;
    }
}
