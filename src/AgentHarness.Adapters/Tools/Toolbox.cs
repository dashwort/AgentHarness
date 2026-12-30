using AgentHarness.Protocol;
using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Security;
using AgentHarness.Domain;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Adapters.Tools;

/// <summary>Registers workspace tools and executes calls through the permission policy.</summary>
public sealed class Toolbox : IToolSet
{
    private readonly string _root;
    private readonly ISkillCatalog _skills;
    private readonly Policy _policy;
    /// <summary>Time limit for attached commands. Non-Studio hosts retain the original default.</summary>
    public int CommandSeconds { get; init; } = 30;

    /// <summary>Transient local output for the current command.</summary>
    public Action<string>? CommandProgress
    {
        get; init;
    }

    private readonly Func<HostCommand, CancellationToken, ValueTask<Output>> _runHost;
    private readonly Dictionary<string, HostTool> _catalog;
    private readonly ToolExecution _execution;
    private readonly OutputStore _output;
    private readonly WorkspaceFiles _files;
    private readonly HashSet<string>? _enabled;

    internal int PageSize => _output.PageSize;

    internal ToolBudget? Budget => _output.Budget;

    internal Policy Guard => _policy;

    /// <inheritdoc/>
    public string Summary => _policy.Summary;

    /// <summary>Gets the available tool definitions.</summary>
    public IReadOnlyList<Tool> Tools
    {
        get;
    }

    /// <summary>Creates a toolbox for a workspace and optional custom tools.</summary>

    public Toolbox(string root, ISkillCatalog skills, Policy policy,
        IEnumerable<HostTool>? custom = null, OutputStore? output = null,
        IEnumerable<string>? enabledTools = null, Func<HostCommand, CancellationToken, ValueTask<Output>>? runHost = null)
    {
        _root = Path.GetFullPath(root);

        _skills = skills;

        _policy = policy;

        _runHost = runHost ?? HostCommand.RunAsync;

        _output = output ?? new OutputStore();

        _execution = new ToolExecution(_output);

        _enabled = enabledTools?.ToHashSet(StringComparer.Ordinal);

        _catalog = BuildTools(custom ?? []).ToDictionary(entry => entry.Definition.Name);

        _files = new WorkspaceFiles(_root, Includes(BuiltinToolNames.EditFile));

        Tools = _catalog.Values.Select(entry => entry.Definition).ToArray();
    }

    internal bool Selected(string name)
    {
        bool selected = _enabled == null || _enabled.Contains(name);

        return selected;
    }

    internal bool Includes(string name)
    {
        bool included = _catalog.ContainsKey(name);

        return included;
    }

    private IEnumerable<HostTool> BuildTools(IEnumerable<HostTool> custom)
    {
        var definitions = BuiltinDefinitions();

        foreach (var entry in definitions)
        {
            var tool = entry.Definition;

            if (!_policy.Offers(tool.Name) || !Selected(tool.Name))
            {
                continue;
            }

            bool explicitInitial = _enabled?.Contains(tool.Name) == true && !Selected(BuiltinToolNames.SearchTools);

            var definition = tool with
            {
                Initial = tool.Initial || explicitInitial
            };

            yield return new(definition, entry.Handler);
        }

        if (_policy.Trusted)
        {
            foreach (var extension in custom.Where(e => e.AllowInFullAccess && Selected(e.Definition.Name)))
            {
                var source = extension.Definition;

                bool allowed = source.Effect is ToolEffect.Unknown or ToolEffect.Inspect or ToolEffect.Write;

                if (!allowed || source.Registration.Purpose == ToolPurpose.Execute || BuiltinToolNames.IsPlan(source.Name))
                {
                    throw new ArgumentException("Custom tools cannot claim reserved execution or session capabilities.", nameof(custom));
                }

                bool group = source.Effect == ToolEffect.Inspect && source.Registration.IndependentRead;

                var definition = source with
                {
                    Initial = !Selected(BuiltinToolNames.SearchTools) && _enabled?.Contains(source.Name) == true,
                    Registration = new(source.Registration.ResourceField, group)
                };

                yield return new(definition, extension.Handler, AllowInFullAccess: true);
            }
        }
    }

    private IEnumerable<HostTool> BuiltinDefinitions()
    {
        foreach (var spec in Specs)
        {
            string description = spec.Description;

            if (spec.Access == ToolAccess.Command)
            {
                description = CommandHelp(_policy.Settings.Mode == Profile.Project);
            }

            var effect = spec.Access switch
            {
                ToolAccess.Command => ToolEffect.Command,
                ToolAccess.Write => ToolEffect.Write,
                _ => ToolEffect.Inspect
            };

            var tool = ToolDiscovery.Define(spec.Name, description, spec.Fields, spec.Initial) with
            {
                Effect = effect,
                Registration = spec.Bind(_policy)
            };

            yield return new(tool, (call, token) => spec.Invoke(this, call, token));
        }
    }

    private string CommandHelp(bool project)
    {
        string help = $"Run {_policy.Runners.Shell} in {_root} with host rights. " +
            "Pipe scripted input. Propagate child exit codes. For user interaction open a separate terminal (Start-Process on Windows). " +
            "Verify the requested outcome. Launcher success alone cannot prove readiness.";

        if (project)
        {
            help += " Each command needs user approval. Stop on denial.";
        }

        return help;
    }

    /// <summary>Executes an authorized call and translates file errors into tool output.</summary>

    public async ValueTask<Output> ExecuteAsync(Call call, CancellationToken token)
    {
        try
        {
            var checkedOutput = await Check(call, token);

            return checkedOutput;
        }
        catch (FileNotFoundException)
        {
            var fileMissing = new Output("File not found.", OutputKind.Failure);

            return fileMissing;
        }
        catch (DirectoryNotFoundException)
        {
            var directoryMissing = new Output("Directory not found.", OutputKind.Failure);

            return directoryMissing;
        }
        catch (UnauthorizedAccessException)
        {
            var accessDenied = new Output("Access denied.", OutputKind.Denied);

            return accessDenied;
        }
        catch (IOException)
        {
            var ioFailure = new Output("I/O operation failed.", OutputKind.Failure);

            return ioFailure;
        }
    }

    private async ValueTask<Output> Check(Call call, CancellationToken token)
    {
        if (!_catalog.ContainsKey(call.Name))
        {
            var disabled = Disabled(call.Name);

            return disabled;
        }

        if (!call.Valid())
        {
            var malformed = Output.Invalid("Malformed arguments.");

            return malformed;
        }

        var spec = Specs.FirstOrDefault(candidate => candidate.Name == call.Name);

        if (spec?.Accepts(call) == false)
        {
            bool file = spec.Access is ToolAccess.Read or ToolAccess.Write;

            bool restricted = file && !_policy.ValidFile(call);

            var invalid = Output.Invalid("Malformed arguments. Check the required fields and types.", restricted);

            return invalid;
        }

        var result = await Invoke(call, token);

        return result;
    }

    private Output Disabled(string name)
    {
        string message = "Tool is unavailable or disabled.";

        var denied = Output.Invalid(message, denied: true);

        return denied;
    }

    private async ValueTask<Output> Invoke(Call call, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (!_catalog.TryGetValue(call.Name, out var entry))
        {
            var disabled = Disabled(call.Name);

            return disabled;
        }

        var metadata = entry.Definition.Registration;

        if (metadata.Workspace && InvalidRootedPath(call.Get(metadata.ResourceField!)))
        {
            var invalidPath = new Output("Use a project-relative path. Use . for the project folder.", OutputKind.Failure);

            return invalidPath;
        }

        if (metadata.Purpose == ToolPurpose.Create && _policy.ValidFile(call))
        {
            string target = _files.PathFor(call);

            if (File.Exists(target) || Directory.Exists(target))
            {
                var collision = _files.ExistingFile();

                return collision;
            }
        }

        var decision = await Authorized(call, entry, token);

        if (!decision.Allowed)
        {
            var denied = Output.Reject("Permission denied.", decision.Refused);

            return denied;
        }

        var result = await _execution.ExecuteAsync(entry, call, token);

        return result;
    }

    private static bool InvalidRootedPath(string? path)
    {
        if (path == null)
        {
            return false;
        }

        bool invalid = Path.IsPathRooted(path) || path.Contains(':');

        return invalid;
    }

    private ValueTask<(bool Allowed, bool Refused)> Authorized(Call call, HostTool entry, CancellationToken token)
    {
        var approval = entry.Definition.Registration.Approval;

        if (approval == ToolApproval.ReviewCommand)
        {
            // Command approval belongs to the handler that binds the exact launch request.
            var reviewedByHandler = ValueTask.FromResult((_policy.CanReviewCommand, false));

            return reviewedByHandler;
        }

        if (approval == ToolApproval.Host)
        {
            var trusted = ValueTask.FromResult((_policy.Trusted, false));

            return trusted;
        }

        var allowed = _policy.DecideAsync(call, token);

        return allowed;
    }

    private async Task<Output> RunCommand(Call call, CancellationToken token)
    {
        var request = new HostCommand(_root, call.Require("command"), _policy.Runners.Shell!, CommandSeconds, CommandProgress);

        if (!_policy.Trusted && !await ReviewCommand(request, token))
        {
            var denied = Output.Reject("Command denied. Verification skipped. Do not retry using another tool.", true);

            return denied;
        }

        token.ThrowIfCancellationRequested();

        var runCommandResult = await _runHost(request, token);

        return runCommandResult;
    }

    private async ValueTask<bool> ReviewCommand(HostCommand request, CancellationToken token)
    {
        if (!_policy.CanReviewCommand || !_policy.MatchesFolder(request.Folder) || !request.Current())
        {
            return false;
        }

        bool approved = await _policy.ConfirmAsync(request.Review, token);

        bool valid = approved && !token.IsCancellationRequested && request.Current();

        return valid;
    }

    private static readonly ToolSpec[] Specs =
    [
        new(BuiltinToolNames.ListDirectory, "List folder contents, files and subdirectories.", "path?", ToolAccess.Read, true,
            (box, call, _) => ValueTask.FromResult(box._files.ListDirectory(call))),
        new(BuiltinToolNames.SearchContent, "Find text recursively in workspace files. Like grep.", "query path?", ToolAccess.Read, true,
            async (box, call, token) => await box._files.Search(box._files.PathFor(call), call.Require("query"), token)),
        new(BuiltinToolNames.ReadFile, "Read workspace text. Offset and limit count characters. Negative offset reads from end.",
            "path offset? limit?", ToolAccess.Read, true,
            async (box, call, token) => await FilePage.ReadAsync(box._files.PathFor(call), call, token, box._output.PageSize)),
        new(BuiltinToolNames.WriteFile, "Create a new file. Existing files cannot be overwritten.", "path content", ToolAccess.Write, true,
            async (box, call, token) => await box._files.Write(call, box._files.PathFor(call), token)),
        new(BuiltinToolNames.EditFile, "Replace one exact match in a file. Read again if the match fails.", "path old new", ToolAccess.Write, true,
            async (box, call, token) => await box._files.Write(call, box._files.PathFor(call), token)),
        new(BuiltinToolNames.RunCommand, "", "command", ToolAccess.Command, true,
            async (box, call, token) => await box.RunCommand(call, token)),
        new(BuiltinToolNames.SearchTools, "Find enabled optional tools by name or purpose.", "query", ToolAccess.Utility, true,
            (box, call, _) => ValueTask.FromResult(ToolDiscovery.SearchTools(call, box.Tools))),
        new(BuiltinToolNames.SearchSkills, "Find relevant workflow instructions.", "query", ToolAccess.Skill, false,
            (box, call, _) => ValueTask.FromResult(ToolDiscovery.SearchSkills(call, box._skills.Skills))),
        new(BuiltinToolNames.LoadSkill, "Read a skill or its named resource.", "name resource?", ToolAccess.Skill, false,
            async (box, call, token) => new(await box._skills.LoadAsync(call.Require("name"), call.Get("resource"), token))),
        new(BuiltinToolNames.GetOutput, "Retrieve large output by id. Negative offset reads from end.", "id offset? limit?", ToolAccess.Utility, false,
            async (box, call, token) => await box._output.GetOutput(call, token))
    ];

    internal static ToolAccess AccessFor(string name)
    {
        var spec = Specs.FirstOrDefault(item => item.Name == name);

        var access = spec?.Access ?? ToolAccess.None;

        return access;
    }
}
