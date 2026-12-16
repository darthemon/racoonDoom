namespace RacoonDoom.Core.Models;

/// <summary>
/// 가림 오버레이 시각 스타일.
/// </summary>
public enum MaskStyle
{
    SolidBox = 0,
    FrostedBlur = 1
}

/// <summary>
/// 스포일러 탐지 강도.
/// </summary>
public enum DetectionIntensity
{
    Standard = 0,
    Ironclad = 1
}

/// <summary>
/// 텍스트 및 좌표가 추출된 원본 엔진.
/// </summary>
public enum DetectionSource
{
    Uia = 0,
    Ocr = 1
}

/// <summary>
/// CPU 및 메모리 사용량과 감지 반응 속도의 균형 프로필.
/// </summary>
public enum PerformanceProfile
{
    Eco = 0,
    Balanced = 1,
    Fast = 2
}
