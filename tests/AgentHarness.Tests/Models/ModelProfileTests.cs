using AgentHarness.Core.Domain;
using Xunit;

namespace AgentHarness.Tests.Models;

public class ModelProfileTests
{
    [Fact]
    public void CapsReadPagesSoOffsetsFitTheRuntimeBudget()
    {
        var limits = new Limits(ToolChars: 64000, Context: 8192);

        Assert.InRange(limits.ReadPageSize(), 2048, 3996);

        Assert.Equal(1800, new Limits().ReadPageSize());
    }

    [Fact]
    public void PresetControlsContextAndOutput()
    {
        var profile = new ModelProfile(Window: 128000, Output: 12000, ToolChars: 8000, CompactAt: 85, CompactTo: 65);

        var limits = profile.Apply(new Limits());

        Assert.Equal(128000, limits.Context);

        Assert.Equal(12000, limits.Output);

        Assert.Equal(8000, limits.ToolChars);

        Assert.Equal(85, limits.CompactAt);

        Assert.Equal(65, limits.CompactTo);
    }

    [Fact]
    public void RejectInvalidCompactionSettings()
    {
        Assert.Throws<ArgumentException>(() => new ModelProfile(CompactAt: 60, CompactTo: 80).Apply(new Limits()));
    }
}
