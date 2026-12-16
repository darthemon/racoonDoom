using RacoonDoom.Core.Detection;
using RacoonDoom.Core.Models;

namespace RacoonDoom.Core.Tests;

public class RegionMergerTests
{
    [Fact]
    public void Merge_ShouldCombineOverlappingUiaAndOcrRegions_PreferringUiaText()
    {
        SpoilerMatch uia = new(
            "u1",
            "어벤져스: 둠스데이 결말 스포",
            "어벤져스: 둠스데이 결말 스포",
            "둠스데이",
            "표준 보호",
            new ScreenRect(100, 200, 400, 44),
            DetectionSource.Uia,
            "Discord");

        SpoilerMatch ocr = new(
            "o1",
            "어벤져스 둠스데이 결말 스포",
            "어벤져스 둠스데이 결말 스포",
            "둠스데이",
            "표준 보호",
            new ScreenRect(104, 202, 410, 46),
            DetectionSource.Ocr,
            "Discord");

        SpoilerMatch separate = new(
            "u2",
            "라트베리아 유출",
            "라트베리아 유출",
            "라트베리아",
            "표준 보호",
            new ScreenRect(100, 320, 320, 44),
            DetectionSource.Uia,
            "Discord");

        IReadOnlyList<SpoilerMatch> merged = RegionMerger.Merge([ocr, uia, separate]);

        Assert.Equal(2, merged.Count);
        Assert.Equal(DetectionSource.Uia, merged[0].Source);
        Assert.Equal(100, merged[0].Bounds.Left);
        Assert.Equal(514, merged[0].Bounds.Right);
        Assert.Equal("라트베리아 유출", merged[1].OriginalText);
    }
}
