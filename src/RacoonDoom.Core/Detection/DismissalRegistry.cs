using RacoonDoom.Core.Models;

namespace RacoonDoom.Core.Detection;

/// <summary>
/// 세션 동안 개별 [해제]된 스포일러 항목을 기억하여 재가림을 방지하는 레지스트리.
/// </summary>
public sealed class DismissalRegistry
{
    private readonly record struct DismissedEntry(
        string NormalizedText,
        string ProcessName,
        string MatchedRule,
        ScreenRect Bounds);

    private readonly List<DismissedEntry> _entries = [];
    private readonly object _sync = new();

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    public void Dismiss(SpoilerMatch match)
    {
        ArgumentNullException.ThrowIfNull(match);

        lock (_sync)
        {
            DismissedEntry entry = new(
                match.NormalizedText,
                match.ProcessName,
                match.MatchedRule,
                match.Bounds);

            if (!IsDismissedInternal(entry.NormalizedText, entry.ProcessName, entry.MatchedRule, entry.Bounds))
            {
                _entries.Add(entry);
            }
        }
    }

    public bool IsDismissed(SpoilerMatch candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        lock (_sync)
        {
            return IsDismissedInternal(
                candidate.NormalizedText,
                candidate.ProcessName,
                candidate.MatchedRule,
                candidate.Bounds);
        }
    }

    public void ClearAll()
    {
        lock (_sync)
        {
            _entries.Clear();
        }
    }

    private bool IsDismissedInternal(string normalizedText, string processName, string matchedRule, ScreenRect bounds)
    {
        foreach (DismissedEntry entry in _entries)
        {
            if (!string.Equals(entry.ProcessName, processName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(normalizedText)
                && string.Equals(entry.NormalizedText, normalizedText, StringComparison.Ordinal))
            {
                return true;
            }

            if (entry.Bounds.IoU(bounds) >= 0.50)
            {
                return true;
            }

            double dx = entry.Bounds.CenterX - bounds.CenterX;
            double dy = entry.Bounds.CenterY - bounds.CenterY;
            double distSq = (dx * dx) + (dy * dy);
            if (distSq < (35.0 * 35.0)
                && string.Equals(entry.MatchedRule, matchedRule, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (entry.NormalizedText.Length >= 8 && normalizedText.Length >= 8)
            {
                double sim = ComputeBigramDiceSimilarity(entry.NormalizedText, normalizedText);
                if (sim >= 0.85)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static double ComputeBigramDiceSimilarity(string a, string b)
    {
        if (a.Length < 2 || b.Length < 2)
        {
            return string.Equals(a, b, StringComparison.Ordinal) ? 1.0 : 0.0;
        }

        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        int totalA = a.Length - 1;
        for (int i = 0; i < totalA; i++)
        {
            string bigram = a.Substring(i, 2);
            counts[bigram] = counts.TryGetValue(bigram, out int c) ? c + 1 : 1;
        }

        int intersection = 0;
        int totalB = b.Length - 1;
        for (int i = 0; i < totalB; i++)
        {
            string bigram = b.Substring(i, 2);
            if (counts.TryGetValue(bigram, out int c) && c > 0)
            {
                counts[bigram] = c - 1;
                intersection++;
            }
        }

        return (2.0 * intersection) / (totalA + totalB);
    }
}
