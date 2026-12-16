using RacoonDoom.Core.Models;

namespace RacoonDoom.Core.Detection;

/// <summary>
/// UIA와 OCR 등에서 중복 감지된 인접/중첩 스포일러 박스를 하나로 병합합니다.
/// </summary>
public static class RegionMerger
{
    public static IReadOnlyList<SpoilerMatch> Merge(IEnumerable<SpoilerMatch> matches)
    {
        List<SpoilerMatch> result = [];
        foreach (SpoilerMatch item in matches)
        {
            if (item.Bounds.IsEmpty)
            {
                continue;
            }

            int mergeIndex = -1;
            for (int i = 0; i < result.Count; i++)
            {
                if (ShouldMerge(result[i], item))
                {
                    mergeIndex = i;
                    break;
                }
            }

            if (mergeIndex >= 0)
            {
                SpoilerMatch existing = result[mergeIndex];
                ScreenRect union = existing.Bounds.Union(item.Bounds);
                SpoilerMatch preferred = ChoosePreferred(existing, item);
                result[mergeIndex] = preferred with { Bounds = union };
            }
            else
            {
                result.Add(item);
            }
        }

        return result;
    }

    private static bool ShouldMerge(SpoilerMatch a, SpoilerMatch b)
    {
        if (!string.Equals(a.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (a.Bounds.IoU(b.Bounds) >= 0.35)
        {
            return true;
        }

        if (!a.Bounds.Intersects(b.Bounds))
        {
            return false;
        }

        double xOverlap = Math.Min(a.Bounds.Right, b.Bounds.Right) - Math.Max(a.Bounds.Left, b.Bounds.Left);
        double yOverlap = Math.Min(a.Bounds.Bottom, b.Bounds.Bottom) - Math.Max(a.Bounds.Top, b.Bounds.Top);

        double minWidth = Math.Min(a.Bounds.Width, b.Bounds.Width);
        double minHeight = Math.Min(a.Bounds.Height, b.Bounds.Height);

        if (minWidth <= 0 || minHeight <= 0)
        {
            return false;
        }

        return (yOverlap / minHeight) > 0.60 && (xOverlap / minWidth) > 0.40;
    }

    private static SpoilerMatch ChoosePreferred(SpoilerMatch a, SpoilerMatch b)
    {
        // UIA 텍스트가 OCR보다 깔끔하므로 우선 선택, 같으면 더 긴 텍스트 유지
        if (a.Source != b.Source)
        {
            return a.Source == DetectionSource.Uia ? a : b;
        }

        return a.OriginalText.Length >= b.OriginalText.Length ? a : b;
    }
}
