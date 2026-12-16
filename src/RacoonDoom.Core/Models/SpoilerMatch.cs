namespace RacoonDoom.Core.Models;

/// <summary>
/// 스포일러로 판정되어 가림 대상이 된 영역 모델.
/// </summary>
public sealed record SpoilerMatch(
    string MatchKey,
    string OriginalText,
    string NormalizedText,
    string MatchedRule,
    string Category,
    ScreenRect Bounds,
    DetectionSource Source,
    string ProcessName);
