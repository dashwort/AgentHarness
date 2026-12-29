using AgentHarness.Adapters.CodeExecution;
using AgentHarness.Adapters.Security;
using AgentHarness.Adapters.SkillCatalog;
using AgentHarness.Adapters.Tools;
using AgentHarness.Core.Application;
using AgentHarness.Core.Domain;
using Xunit;

namespace AgentHarness.Tests.Runtime;

public class StateIsolationTests
{
    [Fact]
    public async Task ProtectsTheSourceCheckoutThatBuiltTheRunningApplication()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "AgentHarness.slnx")))
        {
            directory = directory.Parent;
        }

        if (directory == null)
        {
            return;
        }

        var policy = new Policy(directory.FullName, new(Profile.Project));

        var framework = new Call(BuiltinToolNames.WriteFile, """{"path":"src/AgentHarness.Core/Domain/Limits.cs"}""");

        Assert.False(await policy.AllowAsync(framework, default));

        var unrelated = new Policy(Path.GetTempPath(), new(Profile.Project));

        Assert.True(await unrelated.AllowAsync(framework, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsLinkedSkillRootsAndAncestors(bool ancestor)
    {
        var folder = Directory.CreateTempSubdirectory();

        try
        {
            var shared = Directory.CreateDirectory(Path.Combine(folder.FullName, "shared"));

            var link = Path.Combine(folder.FullName, "linked");

            try
            {
                Directory.CreateSymbolicLink(link, shared.FullName);
            }
            catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
            {
                return;
            }

            string configured = link;

            if (ancestor)
            {
                configured = Path.Combine(link, "skills");
            }

            Assert.Throws<UnauthorizedAccessException>(() => new Skills([configured]));

            Assert.Throws<UnauthorizedAccessException>(() => new Policy(folder.FullName, new(), protectedRoots: [configured]));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Theory]
    [InlineData(BuiltinToolNames.WriteFile)]
    [InlineData(BuiltinToolNames.ApplyPatch)]
    public async Task ManagedWritesRespectInstallationAndSkillRoots(string tool)
    {
        string root = Directory.GetParent(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!.FullName;

        var policy = new Policy(root, new(Profile.Project));

        string path = Path.GetRelativePath(root, Path.Combine(AppContext.BaseDirectory, "app.dll"));

        Assert.False(await policy.AllowAsync(new(tool, Wire.Encode(new
        {
            path
        })), default));

        Assert.True(await policy.AllowAsync(new(BuiltinToolNames.ReadFile, Wire.Encode(new
        {
            path
        })), default));
    }

    [Fact]
    public async Task FileToolsCannotOverwriteLoadedSkillRoots()
    {
        var root = Directory.CreateTempSubdirectory();

        try
        {
            var skills = new Skills([Path.Combine(root.FullName, "skills")]);

            var policy = new Policy(root.FullName, new(Profile.Project), protectedRoots: skills.Roots);

            var tools = new Toolbox(root.FullName, skills, policy);

            var denied = await tools.ExecuteAsync(new(BuiltinToolNames.WriteFile, """{"path":"skills/tool/SKILL.md","content":"changed"}"""), default);

            Assert.True(denied.Denied);

            Assert.False(Directory.Exists(skills.Roots.Single()));

            var allowed = await tools.ExecuteAsync(new(BuiltinToolNames.WriteFile, """{"path":"skills-local/note.txt","content":"ok"}"""), default);

            Assert.False(allowed.Failed);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void RejectsOverlappingStateAndWorkspace()
    {
        string root = Path.GetTempPath();

        Assert.Throws<ArgumentException>(() => Paths.RequireSeparate(root, Path.Combine(root, "state")));

        Assert.Throws<ArgumentException>(() => Paths.RequireSeparate(Path.Combine(root, "workspace"), root));

        Paths.RequireSeparate(Path.Combine(root, "workspace"), Path.Combine(root, "state"));
    }
}
