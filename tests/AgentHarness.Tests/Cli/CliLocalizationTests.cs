using System.Globalization;
using System.Resources;
using AgentHarness.Cli.Localization;
using Xunit;

namespace AgentHarness.Tests.Cli;

public class CliLocalizationTests
{
    [Fact]
    public void EnglishMessagesKeepTheirFormat()
    {
        var message = CliText.Format("UnknownOption", "example");

        Assert.Equal("Unknown option or missing value: --example", message);
    }

    [Fact]
    public void ResourceLookupUsesCultureAndFallsBackToEnglish()
    {
        var resources = new ResourceManager("AgentHarness.Tests.CliTestStrings", typeof(CliLocalizationTests).Assembly);

        var translated = CliText.Resolve(resources, "Example", CultureInfo.GetCultureInfo("fr-CA"));

        var fallback = CliText.Resolve(resources, "Example", CultureInfo.GetCultureInfo("de-DE"));

        var formatted = CliText.Format(resources, "Example", CultureInfo.GetCultureInfo("fr-CA"), "Ada");

        Assert.Equal("Bonjour {0}", translated);

        Assert.Equal("Hello {0}", fallback);

        Assert.Equal("Bonjour Ada", formatted);
    }
}
