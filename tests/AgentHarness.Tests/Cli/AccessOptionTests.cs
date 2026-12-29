using AgentHarness.Domain;
using AgentHarness.Cli.Configuration;
using AgentHarness.Cli.Hosting;
using Xunit;

namespace AgentHarness.Tests.Cli;

public class AccessOptionTests
{
    [Fact]
    public void RejectCombinedAccessLevels()
    {
        var (options, words) = Options.Parse(["run", "inspect", "--access", "ReadOnly,FullAccess"]);

        Assert.Throws<ArgumentException>(() => new CliWorkspace(options, words).CreatePermissions());
    }

    [Fact]
    public void ProjectRestrictionsAreApplied()
    {
        var (options, words) = Options.Parse(["run", "inspect", "--access", "Project", "--no-commands", "--review-files"]);

        var permissions = new CliWorkspace(options, words).CreatePermissions();

        Assert.Equal(Profile.Project, permissions.Mode);

        Assert.False(permissions.CommandsEnabled);

        Assert.True(permissions.ReviewFiles);
    }

    [Fact]
    public void FullAccessRejectsMisleadingCommandRestrictions()
    {
        var (options, words) = Options.Parse(["run", "inspect", "--access", "FullAccess", "--no-commands"]);

        Assert.Throws<ArgumentException>(() => new CliWorkspace(options, words).CreatePermissions());
    }

    [Theory]
    [InlineData("--mode", "FullAccess")]
    [InlineData("--execution", "Managed")]
    [InlineData("--profile", "Workspace")]
    [InlineData("--filesystem", "deny")]
    public void RejectsObsoleteOptions(string name, string value)
    {
        Assert.Throws<ArgumentException>(() => Options.Parse(["run", "inspect", name, value]));
    }

    [Fact]
    public void ExplicitAccessOverridesConfiguration()
    {
        var file = Path.GetTempFileName();

        try
        {
            File.WriteAllText(file, """{"permissions":{"access":"ReadOnly","no-filesystem":true}}""");

            var (options, _) = Options.Parse(["run", "inspect", "--config", file, "--access", "Project"]);

            Assert.Equal("Project", options["access"]);

            Assert.Equal("true", options["no-filesystem"]);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
