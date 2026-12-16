using RacoonDoom.Core.Detection;
using RacoonDoom.Core.Models;

namespace RacoonDoom.Core.Tests;

public class SpoilerDetectorTests
{
    private readonly SpoilerDetector _detector = new();

    [Theory]
    [InlineData("어벤져스: 둠스데이 예고편 공개됨")]
    [InlineData("듬스데이에서 닥터 둠 등장함")]
    [InlineData("닥터 듬 등장 유출")]
    [InlineData("어벤저스 예고편 라트배리아")]
    [InlineData("둠\u200B스\u200B데\u200B이 결말 스포")]
    [InlineData("어\uFEFF벤\u200B져\u200B스 시크릿 워즈")]
    [InlineData("둠스데이에서 닥터 둠이 진짜 강하게 나오네")]
    [InlineData("라트베리아 왕국 장면 유출")]
    [InlineData("시크릿 워즈로 바로 이어진다고 함")]
    [InlineData("Avengers: Doomsday trailer reaction")]
    [InlineData("Doctor Doom takes over Battleworld in Secret Wars")]
    [InlineData("Latveria castle concept art")]
    public void StandardDirectKeywords_ShouldBeDetected(string text)
    {
        DetectionResult? result = _detector.Evaluate(text, DetectionIntensity.Standard);

        Assert.NotNull(result);
        Assert.True(result.IsSpoiler);
    }

    [Theory]
    [InlineData("어 벤 져 스 스 포 일 러")]
    [InlineData("둠 스 데 이 결 말 봤 어 ?")]
    [InlineData("닥 터 둠 등 장 소 식")]
    [InlineData("라 트 베 리 아")]
    public void KoreanOcrInterSyllableSpaces_ShouldStillBeDetected(string ocrSplitText)
    {
        DetectionResult? result = _detector.Evaluate(ocrSplitText, DetectionIntensity.Standard);

        Assert.NotNull(result);
        Assert.True(result.IsSpoiler);
    }

    [Theory]
    [InlineData("로다주 결말 장면 미쳤다")]
    [InlineData("루소 형제 쿠키 영상 유출됨")]
    [InlineData("RDJ post-credit leak on Reddit")]
    [InlineData("마블 스포일러 주의하세요")]
    [InlineData("둠이 결국 사망한다던데")]
    public void StandardCombinationRules_ShouldMatchAnchorPlusContext(string text)
    {
        DetectionResult? result = _detector.Evaluate(text, DetectionIntensity.Standard);

        Assert.NotNull(result);
        Assert.True(result.IsSpoiler);
    }

    [Theory]
    [InlineData("로다주 오펜하이머 인터뷰 너무 좋았다")]
    [InlineData("루소 형제 차기작 촬영 시작")]
    [InlineData("오늘 오븐에서 쿠키 구웠음")]
    [InlineData("결말이 깔끔한 소설 추천 좀")]
    public void StandardCombinationRules_ShouldNotMatchSingleSideOnly(string text)
    {
        DetectionResult? result = _detector.Evaluate(text, DetectionIntensity.Standard);

        Assert.Null(result);
    }

    [Theory]
    [InlineData("어둠 속의 결말은 항상 여운이 남는다")]
    [InlineData("가둠 스포 당할 뻔")]
    [InlineData("두둠칫 엔딩 요정")]
    [InlineData("아름다움에 대한 후기")]
    public void StandaloneKoreanDoom_ShouldNotFalsePositiveInsideOtherWords(string text)
    {
        DetectionResult? result = _detector.Evaluate(text, DetectionIntensity.Standard);

        Assert.Null(result);
    }

    [Theory]
    [InlineData("오늘 밤 DOOM Eternal 악몽 난이도 간다")]
    [InlineData("Playing DOOM: The Dark Ages tonight")]
    [InlineData("새벽까지 doomscrolling 그만해야지")]
    [InlineData("Doomguy skin looks awesome")]
    [InlineData("Listening to MF DOOM while coding")]
    [InlineData("The Doomsday Clock moved closer to midnight")]
    [InlineData("I cleaned my bedroom before the ending of the movie")]
    [InlineData("That was a marvelous trailer!")]
    [InlineData("Superman fought Doomsday in DC Comics")]
    public void FalsePositiveExclusionsAndWordBoundaries_ShouldNotMatch(string text)
    {
        DetectionResult? standard = _detector.Evaluate(text, DetectionIntensity.Standard);
        DetectionResult? ironclad = _detector.Evaluate(text, DetectionIntensity.Ironclad);

        Assert.Null(standard);
        Assert.Null(ironclad);
    }

    [Fact]
    public void RealSpoilerNextToExcludedTerm_ShouldStillBeDetected()
    {
        string text = "DOOM Eternal 하다가 둠스데이 결말 스포 당함 ㅠㅠ";
        DetectionResult? result = _detector.Evaluate(text, DetectionIntensity.Standard);

        Assert.NotNull(result);
        Assert.True(result.IsSpoiler);
    }

    [Theory]
    [InlineData("판타스틱4 멤버들 귀엽다")]
    [InlineData("엑스맨 유니폼 디자인 공개")]
    [InlineData("썬더볼츠 재미있을까")]
    [InlineData("페드로 파스칼 인터뷰 영상")]
    [InlineData("Thunderbolts and X-Men cast photo")]
    [InlineData("MCU Phase 6 roadmap")]
    public void IroncladKeywords_ShouldNotTriggerStandard_ButShouldTriggerIronclad(string text)
    {
        DetectionResult? standard = _detector.Evaluate(text, DetectionIntensity.Standard);
        DetectionResult? ironclad = _detector.Evaluate(text, DetectionIntensity.Ironclad);

        Assert.Null(standard);
        Assert.NotNull(ironclad);
        Assert.True(ironclad.IsSpoiler);
        Assert.Equal("철통 방어", ironclad.Category);
    }

    [Fact]
    public void CustomKeywords_ShouldRespectWordBoundariesForEnglish_AndMatchKorean()
    {
        string[] custom = ["스파이더맨 노웨이홈", "leakage"];

        DetectionResult? koreanMatch = _detector.Evaluate("오늘 스파이더맨 노웨이홈 다시 봄", DetectionIntensity.Standard, custom);
        DetectionResult? englishBoundaryMiss = _detector.Evaluate("There was no leakages reported", DetectionIntensity.Standard, custom);
        DetectionResult? englishBoundaryHit = _detector.Evaluate("Massive Leakage on Twitter", DetectionIntensity.Standard, custom);

        Assert.NotNull(koreanMatch);
        Assert.Equal("사용자 키워드", koreanMatch.Category);
        Assert.Null(englishBoundaryMiss);
        Assert.NotNull(englishBoundaryHit);
        Assert.Equal("사용자 키워드", englishBoundaryHit.Category);
    }
}
