using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Tests.Runtime;

sealed class GroupedReadTools : IToolRegistry, IToolExecutor, IPermissionPolicy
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

    public ValueTask<bool> AllowAsync(Call call, CancellationToken token)
    {
        bool allowed = call.Get("path") != DeniedPath;

        var result = ValueTask.FromResult(allowed);

        return result;
    }

    public ValueTask<Output> ExecuteAsync(Call call, CancellationToken token)
    {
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
