using AgentHarness.Protocol;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Adapters.SessionStorage;

/// <summary>Routes task extension operations through the existing permission and execution adapters.</summary>
public sealed class TaskTools : IToolSet
{
    private readonly Toolbox _base;
    private readonly Toolbox _private;
    private readonly SessionExtensions _extensions;
    private readonly Dictionary<string, string> _files = new()
    {
        [TaskToolNames.Read] = BuiltinToolNames.ReadFile,
        [TaskToolNames.Write] = BuiltinToolNames.WriteFile,
        [TaskToolNames.List] = BuiltinToolNames.ListDirectory
    };

    /// <summary>Creates task tools scoped to a session.</summary>
    public TaskTools(Toolbox workspace, SessionExtensions extensions)
    {
        _base = workspace;

        var policy = workspace.Guard;

        _extensions = extensions;

        var privatePolicy = new Policy(extensions.Root, policy.Settings,
            (call, token) => policy.ConfirmAsync(call with { Name = TaskToolNames.Write }, token));

        _private = new Toolbox(extensions.Root, new Skills([]), privatePolicy, output: new OutputStore(pageSize: workspace.PageSize) { Budget = workspace.Budget });

        var definitions = _files.Where(pair => workspace.Includes(pair.Value) && workspace.Selected(pair.Key)).Select(pair =>
        {
            var original = workspace.Tools.Single(t => t.Name == pair.Value);

            var definition = original with
            {
                Name = pair.Key,
                Effect = original.Effect == ToolEffect.Write ? ToolEffect.PrivateWrite : original.Effect,
                Description = "Task extension: " + original.Description,
                Initial = !workspace.Tools.Any(t => t.Registration.Purpose == ToolPurpose.Discover),
                Registration = original.Registration with
                {
                    Workspace = false
                }
            };

            return definition;
        }).ToList();

        Tools = [.. workspace.Tools, .. definitions];
    }

    /// <summary>Gets workspace and task extension tools.</summary>
    public IReadOnlyList<Tool> Tools
    {
        get;
    }

    /// <inheritdoc/>
    public string Summary => _base.Summary;

    /// <summary>Executes a task call or delegates to the workspace.</summary>
    public async ValueTask<Output> ExecuteAsync(Call call, CancellationToken token)
    {
        var tool = Tools.FirstOrDefault(t => t.Name == call.Name);

        if (tool == null)
        {
            var disabled = Output.Invalid("Tool is unavailable or disabled.", denied: true);

            return disabled;
        }

        if (_files.TryGetValue(call.Name, out var name))
        {
            var output = await _private.ExecuteAsync(call with
            {
                Name = name
            }, token);

            if (!output.Failed && tool.Effect == ToolEffect.PrivateWrite)
            {
                _extensions.Checkpoint();
            }

            return output;
        }

        var result = await _base.ExecuteAsync(call, token);

        if (!result.Failed && tool.Registration.Purpose == ToolPurpose.Discover && IsTaskQuery(call))
        {
            var lines = Tools.Where(t => IsTask(t.Name)).Select(t => t.Name + " " + t.Description + " " + t.Schema);

            result = result with
            {
                Text = result.Text + "\n" + string.Join("\n", lines),
                Discovered = [.. result.Discovered, .. Tools.Where(t => IsTask(t.Name)).Select(t => t.Name)]
            };
        }

        return result;
    }

    private bool IsTask(string name)
    {
        bool task = _files.ContainsKey(name);

        return task;
    }

    private static bool IsTaskQuery(Call call)
    {
        string query = call.Require("query");

        bool task = query.Contains("task", StringComparison.OrdinalIgnoreCase);

        bool extension = query.Contains("extension", StringComparison.OrdinalIgnoreCase);

        bool match = task || extension;

        return match;
    }

}
