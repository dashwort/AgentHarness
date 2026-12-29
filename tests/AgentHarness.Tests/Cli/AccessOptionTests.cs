using AgentHarness.Cli.Configuration;
using AgentHarness.Cli.Hosting;
using AgentHarness.Adapters.Security;
using Xunit;

namespace AgentHarness.Tests.Cli;

public class AccessOptionTests
{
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
    [InlineData("workspace", false)]
    [InlineData("unattended", false)]
    [InlineData("interactive", true)]
    public void LegacyWorkspaceModesKeepCommandsDisabled(string mode, bool review)
    {
        var (options, words) = Options.Parse(["run", "inspect", "--mode", mode, "--execution", "Managed"]);

        var permissions = new CliWorkspace(options, words).CreatePermissions();

        Assert.Equal(Profile.Project, permissions.Mode);

        Assert.False(permissions.CommandsEnabled);

        Assert.Equal(review, permissions.ReviewFiles);
    }

    [Fact]
    public void ExplicitAccessOverridesLegacyConfig()
    {
        var file = Path.GetTempFileName();

        try
        {
            File.WriteAllText(file, """{"permissions":{"mode":"ReadOnly","filesystem":"deny"}}""");

            var (options, _) = Options.Parse(["run", "inspect", "--config", file, "--access", "Project"]);

            Assert.Equal("Project", options["access"]);

            Assert.Equal("true", options["no-filesystem"]);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void LegacyModeDoesNotGrantHostAccessByNameAlone()
    {
        var (options, _) = Options.Parse(["run", "inspect", "--mode", "FullAccess"]);

        Assert.Equal("LegacyFullAccess", options["access"]);
    }
}
