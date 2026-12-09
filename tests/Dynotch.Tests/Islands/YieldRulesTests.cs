using Dynotch.Core.Islands;

namespace Dynotch.Tests.Islands;

public class YieldRulesTests
{
    [Fact]
    public void List_is_normalized_sorted_and_without_duplicates()
    {
        Assert.Equal(["chrome", "msedge"], YieldRules.Parse(" MSEdge.exe ; chrome;;Chrome "));
        Assert.Equal("chrome;msedge", YieldRules.Format(["msedge", "Chrome.EXE", "chrome"]));
        Assert.Empty(YieldRules.Parse(null));
        Assert.Contains("brave", YieldRules.Parse(YieldRules.DefaultList));
    }

    [Theory]
    [InlineData(YieldApps.Listed, "chrome", true)]
    [InlineData(YieldApps.Listed, "Chrome", true)]
    [InlineData(YieldApps.Listed, "obs64", false)]
    [InlineData(YieldApps.All, "obs64", true)]
    [InlineData(YieldApps.AllExceptListed, "chrome", false)]
    [InlineData(YieldApps.AllExceptListed, "obs64", true)]
    public void Applies_by_mode(YieldApps mode, string process, bool expected) =>
        Assert.Equal(expected, YieldRules.Applies(mode, "chrome;msedge", process));

    [Fact]
    public void Unknown_process_only_counts_for_all()
    {
        Assert.False(YieldRules.Applies(YieldApps.Listed, "chrome", null));
        Assert.True(YieldRules.Applies(YieldApps.All, "chrome", null));
        Assert.True(YieldRules.Applies(YieldApps.AllExceptListed, "chrome", null));
    }
}
