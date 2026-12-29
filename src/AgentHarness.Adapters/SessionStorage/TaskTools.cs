using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Adapters.SessionStorage;

/// <summary>Routes task extension operations through the existing permission and execution adapters.</summary>
public sealed class TaskTools : IToolRegistry, IToolExecutor, IPermissionPolicy, IPolicyBound
{
    private readonly Toolbox _base;
    private readonly Toolbox _private;
    private readonly Policy _policy;
    private readonly SessionExtensions _extensions;
    private readonly Dictionary<string, string> _files = new()
    {
        [TaskToolNames.Read] = BuiltinToolNames.ReadFile,
        [TaskToolNames.Write] = BuiltinToolNames.WriteFile,
        [TaskToolNames.List] = BuiltinToolNames.ListDirectory
    };

    /// <summary>Creates task tools scoped to a session.</summary>
    public TaskTools(Toolbox workspace, Policy policy, SessionExtensions extensions)
    {
        if (!ReferenceEquals(workspace.Guard, policy))
        {
            throw new ArgumentException("Task tools require the workspace policy.");
        }

        _base = workspace;

        _policy = policy;

        _extensions = extensions;

        var privatePolicy = new Policy(extensions.Root, policy.Settings,
            (call, token) => policy.ConfirmAsync(call with { Name = TaskToolNames.Write }, token));

        _private = new Toolbox(extensions.Root, new Skills([]), privatePolicy, pageSize: workspace.PageSize);

        var definitions = _files.Where(pair => workspace.Includes(pair.Value) && workspace.Selected(pair.Key)).Select(pair =>
        {
            var original = workspace.Tools.Single(t => t.Name == pair.Value);

            var definition = original with
            {
                Name = pair.Key,
                Description = "Task extension: " + original.Description,
                Initial = !workspace.Includes(BuiltinToolNames.SearchTools)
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

    /// <summary>Gets the policy enforced by this routed executor.</summary>
    public IPermissionPolicy Guard => this;

    /// <summary>Gets the unchanged workspace permission summary.</summary>
    public string Summary => _policy.Summary;

    /// <summary>Checks ordinary calls using the workspace policy. Task calls are checked by their routed adapters.</summary>
    public ValueTask<bool> AllowAsync(Call call, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (call.Name == BuiltinToolNames.ApplyPatch)
        {
            call = call with
            {
                Name = BuiltinToolNames.EditFile
            };
        }

        if (!Tools.Any(t => t.Name == call.Name))
        {
            var disabled = ValueTask.FromResult(false);

            return disabled;
        }

        if (IsTask(call.Name))
        {
            var taskAllowed = ValueTask.FromResult(true);

            return taskAllowed;
        }

        var allowed = _policy.AllowAsync(call, token);

        return allowed;
    }

    /// <summary>Executes a task call or delegates to the workspace.</summary>
    public async ValueTask<Output> ExecuteAsync(Call call, CancellationToken token)
    {
        if (call.Name == BuiltinToolNames.ApplyPatch)
        {
            call = call with
            {
                Name = BuiltinToolNames.EditFile
            };
        }

        if (!Tools.Any(t => t.Name == call.Name))
        {
            Output disabled = new("Tool is unavailable or disabled.", true, Denied: true);

            return disabled;
        }

        if (_files.TryGetValue(call.Name, out var name))
        {
            var output = await _private.ExecuteAsync(call with
            {
                Name = name
            }, token);

            if (!output.Failed && name == BuiltinToolNames.WriteFile)
            {
                _extensions.Checkpoint();
            }

            return output;
        }

        var result = await _base.ExecuteAsync(call, token);

        if (!result.Failed && call.Name == BuiltinToolNames.SearchTools && IsTaskQuery(call))
        {
            var lines = Tools.Where(t => IsTask(t.Name)).Select(t => t.Name + " " + t.Description + " " + t.Schema);

            result = result with
            {
                Text = result.Text + "\n" + string.Join("\n", lines)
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
