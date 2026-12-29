using System.Text;
using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Security;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using AgentHarness.Core.Ports.Outbound;

namespace AgentHarness.Adapters.Tools;

/// <summary>Registers workspace tools and executes calls through the permission policy.</summary>
public sealed class Toolbox : IToolRegistry, IToolExecutor, IPolicyBound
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
    private readonly Dictionary<string, string> _outputs = [];
    private readonly string? _session;
    private readonly int _pageSize;
    private readonly HashSet<string>? _enabled;

    internal int PageSize => _pageSize;

    /// <summary>Gets the policy used to authorize tool calls.</summary>
    public IPermissionPolicy Guard => _policy;

    /// <summary>Gets the available tool definitions.</summary>
    public IReadOnlyList<Tool> Tools
    {
        get;
    }

    /// <summary>Creates a toolbox for a workspace and optional custom tools.</summary>

    public Toolbox(string root, ISkillCatalog skills, Policy policy,
        IEnumerable<HostTool>? custom = null, string? session = null, int pageSize = 1800,
        IEnumerable<string>? enabledTools = null, Func<HostCommand, CancellationToken, ValueTask<Output>>? runHost = null)
    {
        _root = Path.GetFullPath(root);

        _skills = skills;

        _policy = policy;

        _runHost = runHost ?? HostCommand.RunAsync;

        _session = session;

        _pageSize = pageSize;

        _enabled = enabledTools?.ToHashSet(StringComparer.Ordinal);

        _catalog = BuildTools(custom ?? []).ToDictionary(entry => entry.Definition.Name);

        Tools = _catalog.Values.Select(entry => entry.Definition).ToArray();
    }

    internal bool Selected(string name)
    {
        bool selected = _enabled == null || _enabled.Contains(name);

        if (name == BuiltinToolNames.EditFile && _enabled?.Contains(BuiltinToolNames.ApplyPatch) == true)
        {
            selected = true;
        }

        return selected;
    }

    internal bool Includes(string name)
    {
        bool included = _catalog.ContainsKey(name);

        return included;
    }

    private static Tool Define(string name, string description, string fields, bool initial = false)
    {
        var parameters = fields.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var properties = parameters.ToDictionary(key => key.TrimEnd('?'), DefineProperty);

        var required = parameters.Where(p => !p.EndsWith('?')).ToArray();

        var schema = Wire.Encode(new
        {
            type = "object",
            properties,
            required
        });

        var toolDefinition = new Tool(name, description, schema, initial);

        return toolDefinition;
    }

    private static object DefineProperty(string key)
    {
        string type = "string";

        if (key.TrimEnd('?') is "offset" or "limit")
        {
            type = "integer";
        }

        var definePropertyResult = new
        {
            type
        };

        return definePropertyResult;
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

            bool searchSelected = tool.Name == BuiltinToolNames.SearchTools && _enabled?.Contains(tool.Name) == true;

            var definition = tool with
            {
                Initial = tool.Initial || explicitInitial || searchSelected
            };

            yield return new(definition, entry.Handler);
        }

        if (_policy.Trusted)
        {
            foreach (var extension in custom.Where(e => e.AllowInFullAccess && Selected(e.Definition.Name)))
            {
                var definition = extension.Definition with
                {
                    Initial = !Selected(BuiltinToolNames.SearchTools) && _enabled?.Contains(extension.Definition.Name) == true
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

            var tool = Define(spec.Name, description, spec.Fields, spec.Initial);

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
            var fileMissing = new Output("File not found.", true);

            return fileMissing;
        }
        catch (DirectoryNotFoundException)
        {
            var directoryMissing = new Output("Directory not found.", true);

            return directoryMissing;
        }
        catch (UnauthorizedAccessException)
        {
            var accessDenied = new Output("Access denied.", true, Denied: true);

            return accessDenied;
        }
        catch (IOException)
        {
            var ioFailure = new Output("I/O operation failed.", true);

            return ioFailure;
        }
    }

    private async ValueTask<Output> Check(Call call, CancellationToken token)
    {
        if (call.Name == BuiltinToolNames.ApplyPatch)
        {
            call = call with
            {
                Name = BuiltinToolNames.EditFile
            };
        }

        if (!_catalog.ContainsKey(call.Name))
        {
            var disabled = Disabled(call.Name);

            return disabled;
        }

        if (!call.Valid())
        {
            var invalid = new Output("Malformed arguments.", true);

            return invalid;
        }

        var result = await Invoke(call, token);

        return result;
    }

    private Output Disabled(string name)
    {
        string message = "Tool is unavailable or disabled.";

        Output denied = new(message, true, Denied: true);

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

        if (IsWorkspaceFile(call.Name) && InvalidRootedPath(call.Get("path")))
        {
            var invalidPath = new Output("Use a project-relative path. Use . for the project folder.", true);

            return invalidPath;
        }

        if (call.Name == BuiltinToolNames.WriteFile && _policy.ValidFile(call))
        {
            string target = PathFor(call);

            if (File.Exists(target) || Directory.Exists(target))
            {
                var collision = ExistingFile();

                return collision;
            }
        }

        if (!await Authorized(call, entry, token))
        {
            Output denied = new("Permission denied.", true, Denied: true);

            return denied;
        }

        var result = await ExecuteHandler(entry, call, token);

        return result;
    }

    private static bool IsWorkspaceFile(string name)
    {
        bool file = name is BuiltinToolNames.ListDirectory or BuiltinToolNames.SearchContent or BuiltinToolNames.ReadFile;

        file |= name is BuiltinToolNames.WriteFile or BuiltinToolNames.EditFile;

        return file;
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

    private ValueTask<bool> Authorized(Call call, HostTool entry, CancellationToken token)
    {
        if (call.Name == BuiltinToolNames.RunCommand)
        {
            // These handlers authorize the actual immutable request before launch.
            var reviewedByHandler = ValueTask.FromResult(true);

            return reviewedByHandler;
        }

        if (entry.AllowInFullAccess)
        {
            var trusted = ValueTask.FromResult(_policy.Trusted);

            return trusted;
        }

        var allowed = _policy.AllowAsync(call, token);

        return allowed;
    }

    private async ValueTask<Output> ExecuteHandler(HostTool entry, Call call, CancellationToken token)
    {
        var output = await entry.Handler(call, token);

        if (call.Name is BuiltinToolNames.ReadFile or BuiltinToolNames.GetOutput or BuiltinToolNames.SearchTools)
        {
            return output;
        }

        var prepared = await PrepareOutput(output, token);

        return prepared;
    }

    private string PathFor(Call call)
    {
        var pathForResult = Paths.Inside(_root, call.Get("path") ?? ".");

        return pathForResult;
    }

    private Output SearchTools(Call call)
    {
        var candidates = Tools.Where(t => !t.Initial && t.Name != BuiltinToolNames.SearchTools);

        var matches = Rank.Search(candidates,
            call.Require("query"), t => t.Name, t => t.Description).ToArray();

        var text = string.Join("\n", matches.Select(t => $"{t.Name} {t.Description} {t.Schema}"));

        var searchToolsResult = new Output(text);

        return searchToolsResult;
    }

    private Output SearchSkills(Call call)
    {
        var names = Rank.Search(_skills.Skills, call.Require("query"), s => s.Name, s => s.Description);

        var text = string.Join("\n", names.Select(s => s.Name + " " + s.Description)
            .DefaultIfEmpty("No matching workflow."));

        var skillResults = new Output(text);

        return skillResults;
    }

    private Output ListDirectory(Call call)
    {
        var entries = Paths.Entries(_root, PathFor(call)).Select(FormatEntry).Order(StringComparer.Ordinal);

        var listDirectoryResult = new Output(string.Join("\n", entries));

        return listDirectoryResult;
    }

    private string FormatEntry(string path)
    {
        var entry = Path.GetRelativePath(_root, path);

        if (Directory.Exists(path))
        {
            entry += "/";
        }

        return entry;
    }

    private async Task<Output> RunCommand(Call call, CancellationToken token)
    {
        var request = new HostCommand(_root, call.Require("command"), _policy.Runners.Shell!, CommandSeconds, CommandProgress);

        if (!_policy.Trusted && !await ReviewCommand(request, token))
        {
            Output denied = new("Command denied. Verification skipped. Do not retry using another tool.", true, Denied: true);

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

    private async Task<Output> GetOutput(Call call, CancellationToken token)
    {
        var id = call.Require("id");

        if (!Guid.TryParseExact(id, "N", out _))
        {
            var getOutputResult = new Output("Invalid id.", true);

            return getOutputResult;
        }

        if (_session == null && !_outputs.ContainsKey(id))
        {
            var outputMissing = new Output("Output not found.", true);

            return outputMissing;
        }

        string data;

        if (_session == null)
        {
            data = _outputs[id];
        }
        else
        {
            data = await File.ReadAllTextAsync(Paths.Inside(_session, id + ".txt"), token);
        }

        var sliceResult = Slice(call, data);

        return sliceResult;
    }

    private async Task<Output> PrepareOutput(Output result, CancellationToken token)
    {
        bool commandResult = result.ExitCode != null || result.TimedOut;

        if (commandResult)
        {
            result = result with
            {
                Text = Wire.Encode(new
                {
                    result.ExitCode,
                    result.Stdout,
                    result.Stderr,
                    result.TimedOut,
                    result.Truncated
                })
            };
        }

        int minimum = commandResult ? 0 : 2400;

        if (result.Text.Length <= Math.Max(minimum, _pageSize))
        {
            return result;
        }

        var digest = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(result.Text));

        var reference = Convert.ToHexStringLower(digest.AsSpan(0, 16));

        if (_session == null)
        {
            _outputs[reference] = result.Text;
        }
        else
        {
            await File.WriteAllTextAsync(Paths.Inside(_session, reference + ".txt"), result.Text, token);
        }

        var preview = ContextManager.Clip(result.Text, _pageSize);

        if (commandResult)
        {
            preview = CommandPreview(result);
        }

        var prepareOutputResult = result with
        {
            Text = preview,
            Reference = reference
        };

        return prepareOutputResult;
    }

    private static string StreamPreview(string text, int limit)
    {
        if (text.Length <= limit)
        {
            return text;
        }

        var preview = text[..(limit / 2)] + "…" + text[^(limit / 2)..];

        return preview;
    }

    private string CommandPreview(Output result)
    {
        int limit = Math.Max(1, _pageSize / 2);

        string stdout = StreamPreview(result.Stdout ?? "", limit);

        string stderr = StreamPreview(result.Stderr ?? "", limit);

        var preview = Wire.Encode(new
        {
            result.ExitCode,
            Stdout = stdout,
            Stderr = stderr,
            result.TimedOut,
            result.Truncated,
            PreviewTruncated = true
        });

        return preview;
    }

    private static Output Slice(Call call, string data)
    {
        int offset = int.Parse(call.Get("offset") ?? "0");

        if (offset < 0)
        {
            offset += data.Length;
        }

        var start = Math.Clamp(offset, 0, data.Length);

        var count = Math.Clamp(int.Parse(call.Get("limit") ?? "64000"), 0, data.Length - start);

        var slicedOutput = new Output(data.Substring(start, count));

        return slicedOutput;
    }

    private async Task<Output> Write(Call call, string path, CancellationToken token)
    {
        if (call.Name == BuiltinToolNames.WriteFile)
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                var collision = ExistingFile();

                return collision;
            }

            var created = await SaveFile(path, call.Require("content"), null, token);

            return created;
        }

        string prior = await File.ReadAllTextAsync(path, token);

        string old = call.Require("old");

        int first = prior.IndexOf(old, StringComparison.Ordinal);

        bool invalid = old.Length == 0 || first < 0 || first != prior.LastIndexOf(old, StringComparison.Ordinal);

        if (invalid)
        {
            var stale = new Output("Old text must match exactly once. Use read_file to read the file again.", true);

            return stale;
        }

        string text = prior.Replace(old, call.Require("new"), StringComparison.Ordinal);

        var saved = await SaveFile(path, text, prior, token);

        return saved;
    }

    private Output ExistingFile()
    {
        string message = "File already exists. Use edit_file to change it.";

        if (!Includes(BuiltinToolNames.EditFile))
        {
            message = "File already exists. Editing is unavailable.";
        }

        var collision = new Output(message, true);

        return collision;
    }

    private async Task<Output> SaveFile(string path, string text, string? prior, CancellationToken token)
    {
        var directory = Directory.CreateDirectory(Path.GetDirectoryName(path)!).FullName;

        var temp = Path.Combine(directory, Guid.NewGuid() + ".tmp");

        try
        {
            await File.WriteAllTextAsync(temp, text, token);

            Paths.Inside(_root, Path.GetRelativePath(_root, path));

            if (prior != null && prior != await File.ReadAllTextAsync(path, token))
            {
                var changed = new Output("File changed. Use read_file to read the file again.", true);

                return changed;
            }

            File.Move(temp, path, overwrite: prior != null);
        }
        catch (IOException error) when (prior == null && IsCollision(error))
        {
            var collision = ExistingFile();

            return collision;
        }
        finally
        {
            File.Delete(temp);
        }

        var savedOutput = new Output($"Saved {text.Length} characters.");

        return savedOutput;
    }

    private static bool IsCollision(IOException error)
    {
        bool collision = (error.HResult & 0xffff) is 17 or 80 or 183;

        return collision;
    }

    private async Task<string> Search(string directory, string query, CancellationToken token)
    {
        var text = new StringBuilder();

        if (File.Exists(directory))
        {
            await SearchFile(text, directory, query, token);

            string fileResult = text.ToString();

            return fileResult;
        }

        var pending = new Stack<string>([directory]);

        while (pending.TryPop(out var current))
        {
            foreach (var child in Paths.Entries(_root, current).Order(StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();

                if (Directory.Exists(child))
                {
                    pending.Push(child);

                    continue;
                }

                if (new FileInfo(child).Length >= 2_000_000)
                {
                    continue;
                }

                await SearchFile(text, child, query, token);

                if (text.Length > 64000)
                {
                    var partial = text.ToString();

                    return partial;
                }
            }
        }

        var searchResult = text.ToString();

        return searchResult;
    }

    private async Task SearchFile(StringBuilder text, string child, string query, CancellationToken token)
    {
        int number = 0;

        await foreach (var line in File.ReadLinesAsync(child, token))
        {
            number++;

            if (line.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                text.AppendLine($"{Path.GetRelativePath(_root, child)}:{number}:{line}");
            }

            if (text.Length > 64000)
            {
                break;
            }
        }
    }

    private static readonly ToolSpec[] Specs =
    [
        new(BuiltinToolNames.ListDirectory, "List folder contents, files and subdirectories.", "path?", ToolAccess.Read, true,
            (box, call, _) => ValueTask.FromResult(box.ListDirectory(call))),
        new(BuiltinToolNames.SearchContent, "Find text recursively in workspace files. Like grep.", "query path?", ToolAccess.Read, true,
            async (box, call, token) => new(await box.Search(box.PathFor(call), call.Require("query"), token))),
        new(BuiltinToolNames.ReadFile, "Read workspace text. Offset and limit count characters. Negative offset reads from end.",
            "path offset? limit?", ToolAccess.Read, true,
            async (box, call, token) => await FilePage.ReadAsync(box.PathFor(call), call, token, box._pageSize)),
        new(BuiltinToolNames.WriteFile, "Create a new file. Existing files cannot be overwritten.", "path content", ToolAccess.Write, true,
            async (box, call, token) => await box.Write(call, box.PathFor(call), token)),
        new(BuiltinToolNames.EditFile, "Replace one exact match in a file. Read again if the match fails.", "path old new", ToolAccess.Write, true,
            async (box, call, token) => await box.Write(call, box.PathFor(call), token)),
        new(BuiltinToolNames.RunCommand, "", "command", ToolAccess.Command, true,
            async (box, call, token) => await box.RunCommand(call, token)),
        new(BuiltinToolNames.SearchTools, "Find enabled optional tools by name or purpose.", "query", ToolAccess.Utility, false,
            (box, call, _) => ValueTask.FromResult(box.SearchTools(call))),
        new(BuiltinToolNames.SearchSkills, "Find relevant workflow instructions.", "query", ToolAccess.Skill, false,
            (box, call, _) => ValueTask.FromResult(box.SearchSkills(call))),
        new(BuiltinToolNames.LoadSkill, "Read a skill or its named resource.", "name resource?", ToolAccess.Skill, false,
            async (box, call, token) => new(await box._skills.LoadAsync(call.Require("name"), call.Get("resource"), token))),
        new(BuiltinToolNames.GetOutput, "Retrieve large output by id. Negative offset reads from end.", "id offset? limit?", ToolAccess.Utility, false,
            async (box, call, token) => await box.GetOutput(call, token))
    ];

    internal static ToolAccess AccessFor(string name)
    {
        var spec = Specs.FirstOrDefault(item => item.Name == name);

        var access = spec?.Access ?? ToolAccess.None;

        return access;
    }
}
