using RacoonDoom.Core.Detection;
using RacoonDoom.Core.Models;

namespace RacoonDoom.Core.Tests;

public class DismissalRegistryTests
{
    [Fact]
    public void Dismiss_ShouldSuppressExactAndSlightlyJitteredMatchesInSameProcess()
    {
        DismissalRegistry registry = new();
        SpoilerMatch original = new(
            "k1",
            "어벤져스: 둠스데이 결말 유출됨",
            "어벤져스: 둠스데이 결말 유출됨",
            "둠스데이",
            "표준 보호",
            new ScreenRect(100, 200, 420, 48),
            DetectionSource.Ocr,
            "KakaoTalk");

        registry.Dismiss(original);

        SpoilerMatch exactRepeat = original with { Bounds = new ScreenRect(100, 260, 420, 48) };
        SpoilerMatch jitteredOcr = original with
        {
            OriginalText = "어벤져스: 둠스데이 결말 유출됨!",
            NormalizedText = "어벤져스: 둠스데이 결말 유출됨!",
            Bounds = new ScreenRect(104, 202, 418, 49)
        };
        SpoilerMatch differentApp = original with { ProcessName = "Discord" };
        SpoilerMatch unrelated = new(
            "k2",
            "닥터 둠 카메오 등장 확정",
            "닥터 둠 카메오 등장 확정",
            "닥터 둠",
            "표준 보호",
            new ScreenRect(100, 500, 380, 44),
            DetectionSource.Ocr,
            "KakaoTalk");

        Assert.True(registry.IsDismissed(exactRepeat));
        Assert.True(registry.IsDismissed(jitteredOcr));
        Assert.False(registry.IsDismissed(differentApp));
        Assert.False(registry.IsDismissed(unrelated));
    }

    [Fact]
    public void ClearAll_ShouldReenableAllDismissedItems()
    {
        DismissalRegistry registry = new();
        SpoilerMatch match = new(
            "k1",
            "닥터 둠 스포일러",
            "닥터 둠 스포일러",
            "닥터 둠",
            "표준 보호",
            new ScreenRect(50, 50, 300, 40),
            DetectionSource.Uia,
            "chrome");

        registry.Dismiss(match);
        Assert.Equal(1, registry.Count);
        Assert.True(registry.IsDismissed(match));

        registry.ClearAll();
        Assert.Equal(0, registry.Count);
        Assert.False(registry.IsDismissed(match));
    }
}
