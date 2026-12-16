namespace RacoonDoom.Core.Models;

/// <summary>
/// UIA 또는 로컬 OCR로부터 추출된 단일 텍스트 영역.
/// </summary>
public sealed record TextFragment(
    string Text,
    ScreenRect Bounds,
    DetectionSource Source,
    string ProcessName);
