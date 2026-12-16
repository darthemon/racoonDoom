using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using RacoonDoom.Core.Models;

namespace RacoonDoom.App.Services;

/// <summary>
/// 1차 텍스트 및 좌표 추출 엔진: Windows UI Automation(UIA) 기반.
/// </summary>
public sealed class UiaTextScanner
{
    private const int MaxDepth = 15;
    private const int MaxNodes = 350;
    private const int MaxTextLinesPerControl = 45;
    private const long TimeBudgetMs = 120;

    public Task<IReadOnlyList<TextFragment>> ScanAsync(
        IntPtr hwnd,
        ScreenRect windowBounds,
        string processName,
        CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<TextFragment>>(() =>
        {
            List<TextFragment> fragments = [];
            if (hwnd == IntPtr.Zero || windowBounds.IsEmpty || cancellationToken.IsCancellationRequested)
            {
                return fragments;
            }

            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root is null)
                {
                    return fragments;
                }

                Stopwatch sw = Stopwatch.StartNew();
                TreeWalker walker = TreeWalker.ControlViewWalker;
                int visitedNodes = 0;

                Stack<(AutomationElement Element, int Depth)> stack = new();
                stack.Push((root, 0));

                while (stack.Count > 0)
                {
                    if (cancellationToken.IsCancellationRequested || visitedNodes >= MaxNodes || sw.ElapsedMilliseconds >= TimeBudgetMs)
                    {
                        break;
                    }

                    (AutomationElement element, int depth) = stack.Pop();
                    visitedNodes++;

                    Rect rawRect;
                    bool isOffscreen;
                    string? name;
                    ControlType controlType;
                    try
                    {
                        rawRect = element.Current.BoundingRectangle;
                        isOffscreen = element.Current.IsOffscreen;
                        name = element.Current.Name;
                        controlType = element.Current.ControlType;
                    }
                    catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
                    {
                        continue;
                    }

                    if (isOffscreen || ShouldSkipSubtree(controlType))
                    {
                        continue;
                    }

                    ScreenRect elemRect = ConvertAndClamp(rawRect, windowBounds);
                    if (!elemRect.IsEmpty)
                    {
                        bool isOversizedContainer = elemRect.Area > (windowBounds.Area * 0.65) && elemRect.Height > 420;

                        if (!isOversizedContainer && !string.IsNullOrWhiteSpace(name))
                        {
                            fragments.Add(new TextFragment(name.Trim(), elemRect, DetectionSource.Uia, processName));
                        }

                        if (controlType == ControlType.Edit || controlType == ControlType.ComboBox)
                        {
                            TryExtractValuePattern(element, elemRect, isOversizedContainer, processName, fragments);
                        }

                        if (controlType == ControlType.Document || controlType == ControlType.Edit)
                        {
                            TryExtractTextPatternLines(element, windowBounds, processName, fragments, cancellationToken);
                        }
                    }

                    if (depth >= MaxDepth)
                    {
                        continue;
                    }

                    try
                    {
                        AutomationElement? child = walker.GetFirstChild(element);
                        List<AutomationElement> children = [];
                        while (child is not null && children.Count < 120)
                        {
                            children.Add(child);
                            child = walker.GetNextSibling(child);
                        }

                        for (int i = children.Count - 1; i >= 0; i--)
                        {
                            stack.Push((children[i], depth + 1));
                        }
                    }
                    catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
                    {
                        // 대상 앱이 UI 트리를 변경한 경우 안전하게 건너뜀
                    }
                }
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
            {
                // 창이 닫혔거나 접근할 수 없는 경우 빈 목록 반환
            }

            return fragments;
        }, cancellationToken);
    }

    private static bool ShouldSkipSubtree(ControlType controlType)
        => controlType == ControlType.ScrollBar
           || controlType == ControlType.Thumb
           || controlType == ControlType.Separator
           || controlType == ControlType.MenuBar
           || controlType == ControlType.TitleBar
           || controlType == ControlType.StatusBar
           || controlType == ControlType.Image
           || controlType == ControlType.ProgressBar;

    private static void TryExtractValuePattern(
        AutomationElement element,
        ScreenRect elemRect,
        bool isOversizedContainer,
        string processName,
        List<TextFragment> fragments)
    {
        if (isOversizedContainer)
        {
            return;
        }

        try
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out object? patternObj)
                && patternObj is ValuePattern valuePattern)
            {
                string val = valuePattern.Current.Value;
                if (!string.IsNullOrWhiteSpace(val))
                {
                    fragments.Add(new TextFragment(val.Trim(), elemRect, DetectionSource.Uia, processName));
                }
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
        }
    }

    private static void TryExtractTextPatternLines(
        AutomationElement element,
        ScreenRect windowBounds,
        string processName,
        List<TextFragment> fragments,
        CancellationToken ct)
    {
        try
        {
            if (!element.TryGetCurrentPattern(TextPattern.Pattern, out object? patternObj)
                || patternObj is not TextPattern textPattern)
            {
                return;
            }

            TextPatternRange[] visibleRanges = textPattern.GetVisibleRanges();
            if (visibleRanges is null || visibleRanges.Length == 0)
            {
                return;
            }

            int lineCount = 0;
            foreach (TextPatternRange range in visibleRanges)
            {
                if (ct.IsCancellationRequested || lineCount >= MaxTextLinesPerControl)
                {
                    break;
                }

                TextPatternRange lineCursor = range.Clone();
                lineCursor.MoveEndpointByRange(TextPatternRangeEndpoint.End, lineCursor, TextPatternRangeEndpoint.Start);
                lineCursor.ExpandToEnclosingUnit(TextUnit.Line);

                while (lineCount < MaxTextLinesPerControl && !ct.IsCancellationRequested)
                {
                    string lineText = lineCursor.GetText(400);
                    if (!string.IsNullOrWhiteSpace(lineText))
                    {
                        Rect[] rects = lineCursor.GetBoundingRectangles();
                        ScreenRect lineRect = MergeRects(rects, windowBounds);
                        if (!lineRect.IsEmpty && lineRect.Area <= windowBounds.Area * 0.55)
                        {
                            fragments.Add(new TextFragment(lineText.Trim(), lineRect, DetectionSource.Uia, processName));
                        }
                    }

                    lineCount++;
                    int moved = lineCursor.Move(TextUnit.Line, 1);
                    if (moved == 0)
                    {
                        break;
                    }

                    if (lineCursor.CompareEndpoints(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End) > 0)
                    {
                        break;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
        }
    }

    private static ScreenRect MergeRects(Rect[] rects, ScreenRect windowBounds)
    {
        if (rects is null || rects.Length == 0)
        {
            return default;
        }

        ScreenRect union = default;
        foreach (Rect r in rects)
        {
            ScreenRect clamped = ConvertAndClamp(r, windowBounds);
            if (!clamped.IsEmpty)
            {
                union = union.IsEmpty ? clamped : union.Union(clamped);
            }
        }

        return union;
    }

    private static ScreenRect ConvertAndClamp(Rect rect, ScreenRect windowBounds)
    {
        if (rect.IsEmpty || double.IsInfinity(rect.Width) || double.IsInfinity(rect.Height) || rect.Width < 4 || rect.Height < 4)
        {
            return default;
        }

        ScreenRect converted = new(rect.Left, rect.Top, rect.Width, rect.Height);
        return converted.ClampTo(windowBounds);
    }
}
