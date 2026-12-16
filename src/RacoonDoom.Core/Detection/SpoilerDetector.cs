using System.Text.RegularExpressions;
using RacoonDoom.Core.Models;

namespace RacoonDoom.Core.Detection;

public sealed record DetectionResult(bool IsSpoiler, string MatchedRule, string Category);

/// <summary>
/// 《어벤져스: 둠스데이》 스포일러 탐지 엔진 (표준/철통, 영문 단어 경계, 문맥 조합, 오탐 방지).
/// </summary>
public sealed partial class SpoilerDetector
{
    private readonly List<(string Term, Regex Pattern)> _standardEnglish;
    private readonly List<(string Term, Regex Pattern)> _comboAnchorEnglish;
    private readonly List<(string Term, Regex Pattern)> _comboContextEnglish;
    private readonly List<(string Term, Regex Pattern)> _ironcladEnglish;
    private readonly List<(string Term, Regex Pattern)> _dcTerms;
    private readonly List<(string Term, Regex Pattern)> _marvelOverrides;
    private readonly Regex _standaloneKoreanDoomRegex = CreateStandaloneKoreanDoomRegex();

    public SpoilerDetector()
    {
        _standardEnglish = CompileEnglishList(KeywordCatalog.StandardDirectEnglish);
        _comboAnchorEnglish = CompileEnglishList(KeywordCatalog.ComboAnchorsEnglish);
        _comboContextEnglish = CompileEnglishList(KeywordCatalog.ComboContextsEnglish);
        _ironcladEnglish = CompileEnglishList(KeywordCatalog.IroncladAdditionalEnglish);
        _dcTerms = CompileTermList(KeywordCatalog.DcContextTerms);
        _marvelOverrides = CompileTermList(KeywordCatalog.MarvelOverrideTerms);
    }

    public DetectionResult? Evaluate(
        string? text,
        DetectionIntensity intensity,
        IReadOnlyCollection<string>? customKeywords = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string strippedOriginal = TextNormalizer.StripExclusions(text);
        string collapsed = TextNormalizer.CollapseHangulInterSpaces(text);
        string strippedCollapsed = TextNormalizer.StripExclusions(collapsed);

        // 1. 사용자 지정 키워드 우선 검사
        if (customKeywords is { Count: > 0 })
        {
            foreach (string rawKeyword in customKeywords)
            {
                if (string.IsNullOrWhiteSpace(rawKeyword))
                {
                    continue;
                }

                string kw = rawKeyword.Trim();
                if (TextNormalizer.IsPureAsciiOrLatin(kw))
                {
                    Regex regex = TextNormalizer.BuildWordBoundaryRegex(kw);
                    if (regex.IsMatch(strippedOriginal))
                    {
                        return new DetectionResult(true, kw, "사용자 키워드");
                    }
                }
                else
                {
                    if (strippedOriginal.Contains(kw, StringComparison.OrdinalIgnoreCase)
                        || strippedCollapsed.Contains(kw, StringComparison.OrdinalIgnoreCase))
                    {
                        return new DetectionResult(true, kw, "사용자 키워드");
                    }
                }
            }
        }

        // 2. 표준 직접 키워드 (한국어)
        foreach (string ko in KeywordCatalog.StandardDirectKorean)
        {
            if (strippedOriginal.Contains(ko, StringComparison.OrdinalIgnoreCase)
                || strippedCollapsed.Contains(ko, StringComparison.OrdinalIgnoreCase))
            {
                return new DetectionResult(true, ko, "표준 보호");
            }
        }

        // 3. 표준 직접 키워드 (영문 - 단어 경계 적용, DC Doomsday 문맥 예외 처리)
        bool hasDcContext = MatchesAny(_dcTerms, strippedOriginal, strippedCollapsed)
                            && !MatchesAny(_marvelOverrides, strippedOriginal, strippedCollapsed);

        foreach ((string term, Regex pattern) in _standardEnglish)
        {
            if (hasDcContext && term.Equals("doomsday", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (pattern.IsMatch(strippedOriginal))
            {
                return new DetectionResult(true, term, "표준 보호");
            }
        }

        // 4. 표준 문맥 조합 규칙 (인물/작품 앵커 + 스포일러 문맥)
        string? matchedAnchor = FindAnchor(strippedOriginal, strippedCollapsed);
        if (matchedAnchor is not null)
        {
            string? matchedContext = FindContext(strippedOriginal, strippedCollapsed);
            if (matchedContext is not null)
            {
                return new DetectionResult(true, $"{matchedAnchor} + {matchedContext}", "표준 보호(조합)");
            }
        }

        // 5. 철통 방어 모드 추가 키워드
        if (intensity == DetectionIntensity.Ironclad)
        {
            foreach (string ko in KeywordCatalog.IroncladAdditionalKorean)
            {
                if (strippedOriginal.Contains(ko, StringComparison.OrdinalIgnoreCase)
                    || strippedCollapsed.Contains(ko, StringComparison.OrdinalIgnoreCase))
                {
                    return new DetectionResult(true, ko, "철통 방어");
                }
            }

            foreach ((string term, Regex pattern) in _ironcladEnglish)
            {
                if (pattern.IsMatch(strippedOriginal))
                {
                    return new DetectionResult(true, term, "철통 방어");
                }
            }
        }

        return null;
    }

    private string? FindAnchor(string strippedOriginal, string strippedCollapsed)
    {
        foreach (string ko in KeywordCatalog.ComboAnchorsKorean)
        {
            if (strippedOriginal.Contains(ko, StringComparison.OrdinalIgnoreCase)
                || strippedCollapsed.Contains(ko, StringComparison.OrdinalIgnoreCase))
            {
                return ko;
            }
        }

        if (_standaloneKoreanDoomRegex.IsMatch(strippedOriginal))
        {
            return "둠";
        }

        foreach ((string term, Regex pattern) in _comboAnchorEnglish)
        {
            if (pattern.IsMatch(strippedOriginal))
            {
                return term;
            }
        }

        return null;
    }

    private string? FindContext(string strippedOriginal, string strippedCollapsed)
    {
        foreach (string ko in KeywordCatalog.ComboContextsKorean)
        {
            if (strippedOriginal.Contains(ko, StringComparison.OrdinalIgnoreCase)
                || strippedCollapsed.Contains(ko, StringComparison.OrdinalIgnoreCase))
            {
                return ko;
            }
        }

        foreach ((string term, Regex pattern) in _comboContextEnglish)
        {
            if (pattern.IsMatch(strippedOriginal))
            {
                return term;
            }
        }

        return null;
    }

    private static bool MatchesAny(List<(string Term, Regex Pattern)> list, string original, string collapsed)
    {
        foreach ((string _, Regex pattern) in list)
        {
            if (pattern.IsMatch(original) || pattern.IsMatch(collapsed))
            {
                return true;
            }
        }

        return false;
    }

    private static List<(string Term, Regex Pattern)> CompileEnglishList(IEnumerable<string> terms)
        => terms.Select(t => (t, TextNormalizer.BuildWordBoundaryRegex(t))).ToList();

    private static List<(string Term, Regex Pattern)> CompileTermList(IEnumerable<string> terms)
        => terms.Select(t =>
        {
            Regex regex = TextNormalizer.IsPureAsciiOrLatin(t)
                ? TextNormalizer.BuildWordBoundaryRegex(t)
                : new Regex(Regex.Escape(t), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
            return (t, regex);
        }).ToList();

    // "어둠", "가둠", "두둠칫" 등을 제외하고 단독으로 쓰인 한국어 "둠" 또는 조사("둠이", "둠은" 등)만 매칭
    [GeneratedRegex(@"(?<![\uAC00-\uD7A3A-Za-z0-9])둠(?=$|[\s\p{P}\p{S}]|(?:은|는|이|가|을|를|의|도|과|와|로|에서|한테|이랑|랑)(?=$|[\s\p{P}\p{S}]))", RegexOptions.Compiled)]
    private static partial Regex CreateStandaloneKoreanDoomRegex();
}
