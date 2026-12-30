using AgentHarness.Protocol;
using Microsoft.Extensions.DependencyInjection;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SessionStorage;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Application;
using AgentHarness.Domain;
using AgentHarness.Ports.Inbound;
using AgentHarness.Ports.Outbound;

namespace AgentHarness.Composition;

/// <summary>Assembles the default runtime for a workspace.</summary>
public sealed class RuntimeFactory
{
    private readonly RuntimeOptions _options;
    private readonly ISkillCatalog _skills;
    private readonly Policy _policy;

    /// <summary>Creates shared workspace services without starting a model or session.</summary>
    public RuntimeFactory(RuntimeOptions options, ISkillCatalog? catalog = null)
    {
        _options = options;

        _skills = new Skills([]);

        if (options.Permissions.Filesystem)
        {
            _skills = catalog ?? new Skills(options.SkillRoots);
        }

        _policy = new Policy(options.Workspace, options.Permissions, options.Confirm,
            options.SkillRoots.Concat(_skills.Roots), options.ExecutablePath);
    }

    /// <summary>Gets the registered skills.</summary>
    public IReadOnlyList<Skill> Skills => _skills.Skills;

    /// <summary>Creates an isolated skill catalog from explicitly configured roots.</summary>
    public static ISkillCatalog CreateSkills(IEnumerable<string> roots)
    {
        var skills = new Skills(roots);

        return skills;
    }

    /// <summary>Lists the tools available under the configured policy.</summary>
    public async Task<IReadOnlyList<Tool>> ListToolsAsync(CancellationToken token)
    {
        var extensions = new SessionExtensions(Path.Combine(_options.Home, "runs", "catalog"));

        var tools = await CreateTools(null, extensions, new ToolBudget(_options.Limits), token);

        return tools.Tools;
    }

    /// <summary>Creates an inspectable runtime using the same pipeline as the standard runner.</summary>
    public async Task<RuntimeSession> ComposeAsync(string id, IModelProvider model, CancellationToken token,
        IExecutionObserver? observer = null)
    {
        Paths.RequireSeparate(_options.Workspace, _options.Home);

        var sessions = new Sessions(Path.Combine(_options.Home, "runs"), id);

        var folder = sessions.Folder(id);

        var extensions = new SessionExtensions(folder);

        var budget = new ToolBudget(_options.Limits with
        {
            Context = Math.Min(_options.Limits.Context, model.Capabilities.Window)
        });

        var tools = await CreateTools(folder, extensions, budget, token);

        IModelProtocol protocol = new JsonModelProtocol();

        IContextManager context = new ContextManager(protocol);

        if (_options.Permissions.Filesystem)
        {
            context = new WorkspaceContext(_options.Workspace, new TaskContext(context, extensions, tools));
        }

        var ports = _options.Decorate?.Invoke(tools, _policy) ?? tools;

        var services = new ServiceCollection();

        services.AddSingleton(_ => new SessionTrace(folder));

        services.AddSingleton<IExecutionObserver>(services =>
            new SessionObservers(services.GetRequiredService<SessionTrace>(), observer));

        services.AddSingleton<IAgentRunner>(services => new AgentRunner(model, ports, sessions, protocol, context,
            services.GetRequiredService<IExecutionObserver>(), extensions)
        {
            Budget = budget
        });

        var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });

        var session = new RuntimeSession(provider.GetRequiredService<IAgentRunner>(), context, sessions, ports, provider, budget.Defaults);

        return session;
    }

    private async Task<TaskTools> CreateTools(string? folder, SessionExtensions extensions, ToolBudget budget, CancellationToken token)
    {
        IReadOnlyList<HostTool> hosts = [];

        if (_options.McpProgram is string program)
        {
            hosts = await new LocalMcp(_options.Workspace, _policy, program, []).DiscoverAsync(token);
        }

        var output = new OutputStore(folder) { Budget = budget };

        var tools = new Toolbox(_options.Workspace, _skills, _policy, hosts.Concat(_options.AdditionalTools), output,
            _options.EnabledTools)
        {
            CommandSeconds = _options.CommandSeconds,
            CommandProgress = _options.CommandProgress
        };

        var routed = new TaskTools(tools, extensions);

        return routed;
    }
}
