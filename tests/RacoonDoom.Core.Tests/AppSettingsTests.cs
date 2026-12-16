using RacoonDoom.Core.Models;

namespace RacoonDoom.Core.Tests;

public class AppSettingsTests
{
    [Theory]
    [InlineData(PerformanceProfile.Eco, 500, 3200, 1440)]
    [InlineData(PerformanceProfile.Balanced, 350, 1800, 1920)]
    [InlineData(PerformanceProfile.Fast, 250, 1000, 2560)]
    public void PerformanceProfileHelpers_ShouldReturnExpectedIntervalsAndResolution(
        PerformanceProfile profile,
        int expectedDebounce,
        int expectedPoll,
        int expectedMaxDim)
    {
        AppSettings settings = new() { PerformanceProfile = profile };

        Assert.Equal(expectedDebounce, settings.GetEffectiveDebounceMs());
        Assert.Equal(expectedPoll, settings.GetEffectivePollIntervalMs());
        Assert.Equal(expectedMaxDim, settings.GetEffectiveOcrMaxDimension());
    }

    [Fact]
    public void Clone_ShouldPreserveAllAppSettingsAndDefaults()
    {
        AppSettings original = new()
        {
            AutoStartWithWindows = true,
            SidebarTopmost = true,
            StartMinimized = true,
            CloseToTray = true,
            PerformanceProfile = PerformanceProfile.Eco,
            CustomKeywords = ["배틀월드"]
        };

        AppSettings copy = original.Clone();

        Assert.True(copy.AutoStartWithWindows);
        Assert.True(copy.SidebarTopmost);
        Assert.True(copy.StartMinimized);
        Assert.True(copy.CloseToTray);
        Assert.Equal(PerformanceProfile.Eco, copy.PerformanceProfile);
        Assert.Single(copy.CustomKeywords);
    }
}
