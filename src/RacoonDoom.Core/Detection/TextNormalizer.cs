using System.Text.RegularExpressions;

namespace RacoonDoom.Core.Detection;

/// <summary>
/// OCR 띄어쓰기 보정, 정규화 및 오탐 제외 구문 제거 유틸리티.
/// </summary>
public static partial class TextNormalizer
{
    private static readonly Regex HangulInterSpaceRegex = CreateHangulInterSpaceRegex();
    private static readonly Regex MultiWhitespaceRegex = CreateMultiWhitespaceRegex();
    private static readonly Regex[] ExclusionRegexes = BuildExclusionRegexes();

    /// <summary>
    /// 비교용 정규화 문자열을 생성합니다 (앞뒤 공백 제거, 연속 공백 단일화, 소문자 변환).
    /// </summary>
    public static string NormalizeForComparison(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string collapsed = MultiWhitespaceRegex.Replace(text.Trim(), " ");
        return collapsed.ToLowerInvariant();
    }

    /// <summary>
    /// Windows 한국어 OCR이 음절 사이를 띄어 읽는 경우("둠 스 데 이" -> "둠스데이")를 보정합니다.
    /// 영문 단어 경계는 훼손하지 않습니다.
    /// </summary>
    public static string CollapseHangulInterSpaces(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return HangulInterSpaceRegex.Replace(text, string.Empty);
    }

    /// <summary>
    /// DOOM Eternal, doomscrolling 등 무관한 제외 구문을 공백으로 치환합니다.
    /// </summary>
    public static string StripExclusions(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string result = text;
        foreach (Regex regex in ExclusionRegexes)
        {
            result = regex.Replace(result, " ");
        }

        return result;
    }

    public static bool IsPureAsciiOrLatin(string term)
    {
        foreach (char c in term)
        {
            if (c > 0x7F)
            {
                return false;
            }
        }

        return true;
    }

    public static Regex BuildWordBoundaryRegex(string term)
    {
        string escaped = Regex.Escape(term.Trim());
        bool startBoundary = term.Length > 0 && char.IsLetterOrDigit(term[0]);
        bool endBoundary = term.Length > 0 && char.IsLetterOrDigit(term[^1]);

        string prefix = startBoundary ? "(?<![A-Za-z0-9])" : string.Empty;
        string suffix = endBoundary ? "(?![A-Za-z0-9])" : string.Empty;

        return new Regex($"{prefix}{escaped}{suffix}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    }

    private static Regex[] BuildExclusionRegexes()
    {
        List<Regex> list = new(KeywordCatalog.EnglishExclusions.Length + KeywordCatalog.KoreanExclusions.Length);
        foreach (string en in KeywordCatalog.EnglishExclusions)
        {
            list.Add(BuildWordBoundaryRegex(en));
        }

        foreach (string ko in KeywordCatalog.KoreanExclusions)
        {
            list.Add(new Regex(Regex.Escape(ko), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled));
        }

        return [.. list];
    }

    [GeneratedRegex(@"(?<=[\uAC00-\uD7A3])\s+(?=[\uAC00-\uD7A3])", RegexOptions.Compiled)]
    private static partial Regex CreateHangulInterSpaceRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex CreateMultiWhitespaceRegex();
}
